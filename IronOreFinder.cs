using System;
using System.IO;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;

[BepInPlugin("gamemacro.oxyrail.iron", "GameMacro Iron Ore Finder", "1.4.0")]
public sealed class IronOreFinder : BaseUnityPlugin
{
    readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro");
    sealed class Ore
    {
        public Rock_manager rock;
        public MeshFilter[] parts;
        public Vector3 label;
    }
    readonly List<Ore> ores = new List<Ore>();
    readonly List<MeshFilter> visible = new List<MeshFilter>();
    readonly Plane[] planes = new Plane[6];
    bool finder, distance, through, shaderUnavailable;
    double next;
    double showUntil;
    bool f8Held;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);
    Material paint, erase;
    RenderTexture mask;
    CommandBuffer buffer;
    GUIStyle style;

    Camera WorldCamera()
    {
        // EnterCamera assigns activeCamera from now_camera and disables the player view.
        var manager = UplineCamera_Manager.Instance;
        if (manager)
        {
            if (manager.now_camera)
            {
                var alternate = manager.now_camera.GetComponent<Camera>();
                if (alternate && alternate.isActiveAndEnabled)
                {
                    return alternate;
                }
            }
            if (manager.person_camera && manager.person_camera.isActiveAndEnabled)
            {
                return manager.person_camera;
            }
        }
        // FirstPersonWalkView uses this reference even when the camera manager is unavailable.
        var player = Person_Manager_Rigidbody.Instance;
        if (player && player.camera_object && player.camera_object.isActiveAndEnabled)
        {
            return player.camera_object;
        }
        return null;
    }

    void Awake()
    {
        Logger.LogInfo("Iron Ore Finder 1.4.0 ready");
    }

    static bool Mineable(Rock_manager rock)
    {
        return rock && rock.isActiveAndEnabled && !rock.is_fall && rock.CurrentHealth > 0 &&
            rock.Rock_Type == rock_type.Iron;
    }

    void Update()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        // Sample every frame, including while idle. Holding F8 must not extend the timer.
        bool down = GetAsyncKeyState(0x77) < 0;
        bool pressed = down && !f8Held && Application.isFocused;
        f8Held = down;
        bool expired = showUntil > 0 && now >= showUntil;
        if (!pressed && !expired && now < next) return;
        next = now + 0.2;
        ores.Clear();
        bool permanent = File.Exists(Path.Combine(folder, "iron-ore-permanent.enabled"));
        if (permanent || expired) showUntil = 0;
        if (!permanent && pressed) showUntil = now + 10;
        finder = File.Exists(Path.Combine(folder, "iron-ore-finder.enabled"));
        distance = File.Exists(Path.Combine(folder, "iron-ore-distance.enabled"));
        through = File.Exists(Path.Combine(folder, "iron-ore-through.enabled"));
        if (!permanent && showUntil == 0)
        {
            Release();
            return;
        }
        var pool = Objectpool_Manager.Instance;
        if (!finder) Release();
        if (!finder && !distance) return;
        if (!pool || pool.ore_active_list == null) return;
        foreach (var item in pool.ore_active_list)
        {
            if (item == null || !item.is_active || !item.target_object) continue;
            var rock = item.target_object.GetComponent<Rock_manager>();
            if (Mineable(rock))
                ores.Add(new Ore { rock = rock, parts = rock.GetComponentsInChildren<MeshFilter>(true) });
        }
    }

    static Material MakePass(Shader shader, BlendMode source)
    {
        var m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        m.SetInt("_SrcBlend", (int)source);
        m.SetInt("_DstBlend", (int)BlendMode.Zero);
        m.SetInt("_Cull", (int)CullMode.Off);
        m.SetInt("_ZWrite", 0);
        m.SetInt("_ZTest", (int)CompareFunction.Always);
        m.SetColor("_Color", source == BlendMode.Zero ? Color.clear : Color.white);
        return m;
    }

    bool Prepare()
    {
        if (buffer == null)
        {
            var shader = Shader.Find("Hidden/Internal-Colored");
            if (!shader || !shader.isSupported)
            {
                Logger.LogError("Internal-Colored shader unavailable");
                shaderUnavailable = true;
                return false;
            }
            paint = MakePass(shader, BlendMode.One);
            erase = MakePass(shader, BlendMode.Zero);
            buffer = new CommandBuffer { name = "GameMacro iron outline" };
        }
        if (!mask || mask.width != Screen.width || mask.height != Screen.height)
        {
            if (mask) Destroy(mask);
            mask = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            mask.hideFlags = HideFlags.HideAndDontSave;
        }
        if (!mask.IsCreated()) mask.Create();
        return mask.IsCreated();
    }

    bool InSight(Vector3 origin, Vector3 center, Transform root)
    {
        RaycastHit hit;
        Vector3 delta = center - origin;
        return through || !Physics.Raycast(origin, delta, out hit, delta.magnitude,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || hit.collider.transform.IsChildOf(root);
    }

    void DrawParts(Matrix4x4 view, Matrix4x4 projection, Material pass)
    {
        // Pass Unity's projection directly. Pre-flipping for the render target mirrors the GUI mask.
        buffer.SetViewProjectionMatrices(view, projection);
        foreach (var part in visible)
        {
            Mesh mesh = part.sharedMesh;
            var matrix = part.transform.localToWorldMatrix;
            for (int i = 0; i < mesh.subMeshCount; ++i)
                buffer.DrawMesh(mesh, matrix, pass, i, 0);
        }
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || ores.Count == 0) return;
        Camera cam = WorldCamera();
        if (!cam || !cam.isActiveAndEnabled) return;
        if (!Objectpool_Manager.Instance) return;
        Vector3 eye = cam.transform.position;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        visible.Clear();
        foreach (var ore in ores)
        {
            ore.label = Vector3.zero;
            if (!Mineable(ore.rock)) continue;
            foreach (var part in ore.parts)
            {
                if (!part || !part.gameObject.activeInHierarchy || !part.sharedMesh) continue;
                var renderer = part.GetComponent<MeshRenderer>();
                if (!renderer) continue;
                if (!GeometryUtility.TestPlanesAABB(planes, renderer.bounds)) continue;
                var bounds = renderer.bounds;
                if (!InSight(eye, bounds.center, ore.rock.transform)) continue;
                visible.Add(part);
                if (distance && ore.label.z <= 0)
                    ore.label = cam.WorldToScreenPoint(bounds.center + Vector3.up * bounds.extents.y);
            }
        }
        if (visible.Count == 0) return;
        if (finder) DrawOutlines(cam);
        if (distance) DrawDistances(eye);
    }

    void DrawOutlines(Camera cam)
    {
        if (shaderUnavailable) return;
        if (!Prepare()) return;
        // Draw shifted silhouettes into a private texture, then cut out the original shapes.
        buffer.Clear();
        buffer.SetRenderTarget(mask);
        buffer.ClearRenderTarget(false, true, Color.clear);
        var view = cam.worldToCameraMatrix;
        for (int i = 0; i < 8; ++i)
        {
            float angle = i * Mathf.PI / 4;
            var offset = Matrix4x4.Translate(new Vector3(5 * Mathf.Cos(angle) / mask.width,
                5 * Mathf.Sin(angle) / mask.height, 0));
            DrawParts(view, offset * cam.projectionMatrix, paint);
        }
        DrawParts(view, cam.projectionMatrix, erase);
        Graphics.ExecuteCommandBuffer(buffer);
        Color old = GUI.color;
        GUI.color = Color.yellow;
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), mask);
        GUI.color = old;
    }

    void DrawDistances(Vector3 eye)
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
            style.normal.textColor = Color.yellow;
        }
        foreach (var ore in ores)
            if (ore.label.z > 0)
            {
                GUI.Label(new Rect(ore.label.x - 55, Screen.height - ore.label.y - 24, 110, 24),
                    Vector3.Distance(eye, ore.rock.transform.position).ToString("0.0") + " m", style);
            }
    }

    void Release()
    {
        visible.Clear();
        if (buffer == null) return;
        buffer.Release();
        buffer = null;
        Destroy(mask);
        Destroy(paint);
        Destroy(erase);
    }
    void OnDisable() { ores.Clear(); Release(); }
}

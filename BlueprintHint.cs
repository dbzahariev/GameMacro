using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("gamemacro.dig.blueprinthint", "GameMacro Blueprint Hint", "1.4.9")]
public sealed class BlueprintHint : BaseUnityPlugin
{
    const int DefaultShortcut = 0x179; // F10, no modifiers
    const int ShortcutLine = 11;
    const float Duration = 12f;
    const float RevealDistance = 5f;
    int shortcut = DefaultShortcut;
    float nextShortcutRead;
    static readonly string Flag = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GameMacro", "blueprint-hint.enabled");

    static readonly string Settings = Path.Combine(Path.GetDirectoryName(Flag), "shortcuts.txt");

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    MethodInfo worldReady, isHost, players, localPlayer, worldInstance, grid, eyePosition;
    MethodInfo nearest, cellCenter, showHint;
    bool wasDown;
    Harmony hintHarmony;
    static FieldInfo hintPanelField, hintTextField, hintTargetField, hintUntilField;
    static PropertyInfo hintTextProperty;
    static BlueprintHint hintPlugin;
    static bool hintCoordinatesFailed;
    static Vector3 activeHintTarget;
    static float activeHintUntil;
    static OverlayBehaviour overlay;
    static Vector3Int trackedCell;
    static bool tracking;
    static bool targetLocked;
    static object trackedWorld;
    static MethodInfo gridIndex, gridCell, stillThere, getNode;
    static FieldInfo worldView, viewInstance;
    Harmony trackingHarmony;


    void Awake()
    {
        try
        {
            var saver = AccessTools.TypeByName("DigDeliver.GameSaver");
            var world = AccessTools.TypeByName("DigDeliver.WorldState");
            var avatar = AccessTools.TypeByName("DigDeliver.PlayerAvatar");
            var view = AccessTools.TypeByName("DigDeliver.LuckyEffectsView");
            worldReady = AccessTools.PropertyGetter(saver, "WorldReady");
            isHost = AccessTools.PropertyGetter(saver, "IsHost");
            players = AccessTools.PropertyGetter(avatar, "All");
            localPlayer = AccessTools.PropertyGetter(avatar, "Local");
            eyePosition = AccessTools.PropertyGetter(avatar, "EyePosition");
            worldInstance = AccessTools.PropertyGetter(world, "Instance");
            grid = AccessTools.PropertyGetter(world, "Grid");
            nearest = AccessTools.Method(world, "NearestHiddenScroll",
                new[] { typeof(Vector3), typeof(Vector3Int).MakeByRefType() });
            showHint = AccessTools.Method(view, "ShowHint", new[] { typeof(Vector3), typeof(float) });
            if (grid != null)
                cellCenter = AccessTools.Method(grid.ReturnType, "CellCenter", new[] { typeof(Vector3Int) });

            foreach (var method in new[] { worldReady, isHost, players, localPlayer, eyePosition,
                worldInstance, grid, nearest, cellCenter, showHint })
                if (method == null)
                    throw new MissingMethodException("DIG blueprint hint API is unavailable.");

            InstallHintCoordinates(view);
            gridIndex = AccessTools.Method(grid.ReturnType, "Index", new[] { typeof(Vector3Int) });
            gridCell = AccessTools.Method(grid.ReturnType, "Cell", new[] { typeof(int) });
            stillThere = AccessTools.Method(AccessTools.TypeByName("DigDeliver.BlueprintDetector"), "StillThere", new[] { typeof(Vector3Int) });
            worldView = AccessTools.Field(world, "view");
            viewInstance = AccessTools.Field(view, "_instance");
            getNode = AccessTools.Method(worldView.FieldType, "GetNode", new[] { typeof(int) });
            trackingHarmony = new Harmony("gamemacro.dig.blueprinthint.tracking");
            trackingHarmony.Patch(AccessTools.Method(world, "PlayNodeFell", new[] { typeof(int), typeof(int) }), postfix: new HarmonyMethod(typeof(BlueprintHint), "NodeFell"));
            trackingHarmony.Patch(AccessTools.Method(world, "TakeScroll"), postfix: new HarmonyMethod(typeof(BlueprintHint), "ScrollTaken"));
            EnsureOverlay();
            Logger.LogInfo("GameMacro Blueprint Hint is ready.");
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            if (trackingHarmony != null) trackingHarmony.UnpatchSelf();
            enabled = false;
        }
    }

    void EnsureOverlay()
    {
        if (overlay != null) return;
        var go = new GameObject("GameMacro Blueprint Overlay");
        DontDestroyOnLoad(go);
        overlay = go.AddComponent<OverlayBehaviour>();
        overlay.hideFlags = HideFlags.HideAndDontSave;
    }

    // Append the coordinates to the native hint after its original text is updated.
    // The game owns the target, visibility and timer, including the 12-second macro hint.
    void InstallHintCoordinates(Type view)
    {
        try
        {
            hintPanelField = AccessTools.Field(view, "_hint");
            hintTextField = AccessTools.Field(view, "_hintText");
            hintTargetField = AccessTools.Field(view, "_hintTarget");
            hintUntilField = AccessTools.Field(view, "_hintUntil");
            var update = AccessTools.Method(view, "Update", Type.EmptyTypes);
            if (hintPanelField == null || hintTextField == null || hintTargetField == null ||
                hintUntilField == null || update == null)
                throw new MissingMemberException("DIG native blueprint hint UI is unavailable.");
            hintTextProperty = AccessTools.Property(hintTextField.FieldType, "text");
            if (hintTextProperty == null || !hintTextProperty.CanRead || !hintTextProperty.CanWrite)
                throw new MissingMemberException("DIG blueprint hint text is unavailable.");

            hintPlugin = this;
            hintCoordinatesFailed = false;
            hintHarmony = new Harmony("gamemacro.dig.blueprinthint.coordinates");
            hintHarmony.Patch(update, postfix: new HarmonyMethod(typeof(BlueprintHint), "AppendHintCoordinates"));

        }
        catch (Exception error)
        {
            if (hintHarmony != null) hintHarmony.UnpatchSelf();
            hintCoordinatesFailed = true;
            Logger.LogWarning("Blueprint hint extensions not installed: " + error);
        }
    }

    static void StopTracking()
    {
        tracking = false;
        targetLocked = false;
        activeHintUntil = 0f;
        trackedWorld = null;
        if (viewInstance == null || hintUntilField == null) return;
        var view = viewInstance.GetValue(null) as Component;
        if (view != null) hintUntilField.SetValue(view, 0f);
    }

    static void NodeFell(object __instance, int __0, int __1)
    {
        if (!tracking || !ReferenceEquals(trackedWorld, __instance)) return;
        try
        {
            var terrain = hintPlugin.grid.Invoke(__instance, null);
            if ((int)gridIndex.Invoke(terrain, new object[] { trackedCell }) != __0) return;
            trackedCell = (Vector3Int)gridCell.Invoke(terrain, new object[] { __1 });
            activeHintTarget = (Vector3)hintPlugin.cellCenter.Invoke(terrain, new object[] { trackedCell });
        }
        catch (Exception error) { hintPlugin.Logger.LogWarning(error); StopTracking(); }
    }

    static void ScrollTaken(object __instance, int __0)
    {
        if (!tracking || !ReferenceEquals(trackedWorld, __instance)) return;
        try
        {
            var terrain = hintPlugin.grid.Invoke(__instance, null);
            if ((int)gridIndex.Invoke(terrain, new object[] { trackedCell }) == __0) StopTracking();
        }
        catch (Exception error) { hintPlugin.Logger.LogWarning(error); StopTracking(); }
    }

    void RefreshTracking()
    {
        if (!tracking) return;
        if (!targetLocked && Time.time >= activeHintUntil) { StopTracking(); return; }
        try
        {
            if (!File.Exists(Flag) || !(bool)worldReady.Invoke(null, null) || !(bool)isHost.Invoke(null, null) ||
                !ReferenceEquals(trackedWorld, worldInstance.Invoke(null, null)) ||
                (!targetLocked && !(bool)stillThere.Invoke(null, new object[] { trackedCell }))) { StopTracking(); return; }
            var connected = players.Invoke(null, null) as ICollection;
            if (connected == null || connected.Count != 1) { StopTracking(); return; }
            var terrain = grid.Invoke(trackedWorld, null);
            activeHintTarget = (Vector3)cellCenter.Invoke(terrain, new object[] { trackedCell });
            var nodeView = worldView.GetValue(trackedWorld) as Component;
            if (nodeView != null)
            {
                var node = getNode.Invoke(nodeView, new object[] { gridIndex.Invoke(terrain, new object[] { trackedCell }) }) as Component;
                if (node != null) activeHintTarget = node.transform.position;
            }
            var player = localPlayer.Invoke(null, null) as Component;
            if (player == null) { StopTracking(); return; }
            if (Vector3.Distance((Vector3)eyePosition.Invoke(player, null), activeHintTarget) <= RevealDistance)
                targetLocked = true;
            if (viewInstance != null && hintTargetField != null)
            {
                var view = viewInstance.GetValue(null) as Component;
                if (view != null) hintTargetField.SetValue(view, activeHintTarget);
            }
        }
        catch (Exception error) { Logger.LogWarning(error); StopTracking(); }
    }

    static void AppendHintCoordinates(object __instance)
    {
        if (hintCoordinatesFailed) return;
        try
        {
            var panel = hintPanelField.GetValue(__instance) as RectTransform;
            if (panel == null || !panel.gameObject.activeInHierarchy ||
                Time.time >= (float)hintUntilField.GetValue(__instance)) return;

            var label = hintTextField.GetValue(__instance) as Component;
            if (label == null) return;
            var labelRect = label.transform as RectTransform;
            if (labelRect == null) return;

            var panelSize = panel.sizeDelta;
            var textSize = labelRect.sizeDelta;
            if (panelSize.y < 148f)
                panel.sizeDelta = new Vector2(panelSize.x, 148f);
            if (textSize.y < 64f)
                labelRect.sizeDelta = new Vector2(textSize.x, 64f);

            var target = (Vector3)hintTargetField.GetValue(__instance);
            string original = hintTextProperty.GetValue(label, null) as string;
            if (string.IsNullOrEmpty(original)) return;
            int marker = original.IndexOf("\nX: ", StringComparison.Ordinal);
            if (marker >= 0)
                original = original.Substring(0, marker);
            string coordinates = string.Format("X: {0}    Y: {1}    Z: {2}",
                (int)target.x, (int)target.y, (int)target.z);
            hintTextProperty.SetValue(label, original + "\n" + coordinates, null);
        }
        catch (Exception error)
        {
            hintCoordinatesFailed = true;
            if (hintPlugin != null)
                hintPlugin.Logger.LogWarning("Blueprint coordinates disabled: " + error);
        }
    }

    void OnDestroy()
    {
        BackpackLamp.Release();
        if (hintHarmony != null) hintHarmony.UnpatchSelf();
        if (trackingHarmony != null) trackingHarmony.UnpatchSelf();
        StopTracking();
        if (hintPlugin == this) hintPlugin = null;
        if (overlay != null)
        {
            Destroy(overlay.gameObject);
            overlay = null;
        }
    }

    static bool Down(int key)
    {
        return (GetAsyncKeyState(key) & 0x8000) != 0;
    }

    static int CurrentModifiers()
    {
        return (Down(0x11) ? 1 : 0) | (Down(0x12) ? 2 : 0) | (Down(0x10) ? 4 : 0);
    }

    static bool ValidShortcut(int value)
    {
        int key = value & 255;
        return value >= 256 && value < 2304 && key != 0 && key != 0x78 && key != 0x45 &&
            key != 0x10 && key != 0x11 && key != 0x12 && (key < 0xA0 || key > 0xA5) && value != 0x17A;
    }

    bool ShortcutDown()
    {
        return Down(shortcut & 255) && CurrentModifiers() == (shortcut >> 8) - 1;
    }

    void ReloadShortcut()
    {
        try
        {
            int next = DefaultShortcut;
            if (File.Exists(Settings))
            {
                string[] lines = File.ReadAllLines(Settings);
                int value;
                if (lines.Length > ShortcutLine && int.TryParse(lines[ShortcutLine], out value) && ValidShortcut(value))
                    next = value;
                else
                {
                    int[] keys = { 0x174, 0x175, 0x17A, 0x176, 0x177, DefaultShortcut };
                    int[] indexes = { 0, 1, 2, 7, 9 };
                    for (int i = 0; i < indexes.Length; i++)
                    {
                        if (i == 2 || lines.Length <= indexes[i] || !int.TryParse(lines[indexes[i]], out value)) continue;
                        if (i < 2 && value >= 0 && value < 96)
                            value = ((value / 12 + 1) << 8) | (0x70 + value % 12);
                        if (value >= 256 && value < 2304 && (value & 255) != 0) keys[i] = value;
                    }
                    for (int i = 0; i < keys.Length; i++)
                    {
                        if (i == 2 || (keys[i] != 0x17A && Array.IndexOf(keys, keys[i], 0, i) < 0)) continue;
                        int replacement = 0x174;
                        while (Array.IndexOf(keys, replacement) >= 0 || (i == 5 && !ValidShortcut(replacement))) replacement++;
                        keys[i] = replacement;
                    }
                    next = keys[5];
                }
            }
            if (shortcut != next)
            {
                shortcut = next;
                wasDown = ShortcutDown();
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void Update()
    {
        BulgarianLocalization.Tick(Logger);
        BackpackLamp.Tick(Logger);
        RefreshTracking();
        if (Time.unscaledTime >= nextShortcutRead)
        {
            nextShortcutRead = Time.unscaledTime + 0.5f;
            ReloadShortcut();
        }
        bool down = ShortcutDown();
        bool pressed = down && !wasDown;
        wasDown = down;
        if (!pressed || !Application.isFocused || Cursor.lockState != CursorLockMode.Locked || !File.Exists(Flag))
            return;

        try
        {
            if (!(bool)worldReady.Invoke(null, null) || !(bool)isHost.Invoke(null, null))
                return;
            var connectedPlayers = players.Invoke(null, null) as ICollection;
            var player = localPlayer.Invoke(null, null) as Component;
            var world = worldInstance.Invoke(null, null) as Component;
            if (connectedPlayers == null || connectedPlayers.Count != 1 || player == null || world == null)
                return;

            if (tracking && targetLocked && ReferenceEquals(trackedWorld, world))
            {
                showHint.Invoke(null, new object[] { activeHintTarget, Duration });
                activeHintUntil = Time.time + Duration;
                return;
            }
            object terrain = grid.Invoke(world, null);
            if (terrain == null)
                return;
            object[] search = { eyePosition.Invoke(player, null), default(Vector3Int) };
            if ((bool)nearest.Invoke(world, search))
            {
                object target = cellCenter.Invoke(terrain, new[] { search[1] });
                showHint.Invoke(null, new[] { target, (object)Duration });
                trackedWorld = world;
                trackedCell = (Vector3Int)search[1];
                activeHintTarget = (Vector3)target;
                activeHintUntil = Time.time + Duration;
                tracking = true;
                targetLocked = Vector3.Distance((Vector3)search[0], activeHintTarget) <= RevealDistance;
            }
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            enabled = false;
        }
    }

    sealed class OverlayBehaviour : MonoBehaviour
    {
        static Texture2D pixel;
        static GUIStyle boxStyle;
        static GUIStyle markerStyle;
        static GUIStyle labelStyle;

        void Awake()
        {
            hideFlags = HideFlags.HideAndDontSave;
            if (pixel == null)
            {
                pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                pixel.SetPixel(0, 0, Color.white);
                pixel.Apply();
                pixel.hideFlags = HideFlags.HideAndDontSave;
            }
        }

        void EnsureStyles()
        {
            if (boxStyle == null)
            {
                boxStyle = new GUIStyle(GUI.skin.box);
                boxStyle.alignment = TextAnchor.MiddleCenter;
                boxStyle.fontSize = 18;
                boxStyle.fontStyle = FontStyle.Bold;
                boxStyle.normal.textColor = Color.white;
                boxStyle.padding = new RectOffset(10, 10, 6, 6);
            }
            if (markerStyle == null)
            {
                markerStyle = new GUIStyle(GUI.skin.label);
                markerStyle.alignment = TextAnchor.MiddleCenter;
                markerStyle.fontSize = 14;
                markerStyle.fontStyle = FontStyle.Bold;
                markerStyle.normal.textColor = new Color(0.45f, 0.95f, 1f, 1f);
            }
            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label);
                labelStyle.alignment = TextAnchor.MiddleCenter;
                labelStyle.fontSize = 16;
                labelStyle.fontStyle = FontStyle.Bold;
                labelStyle.normal.textColor = Color.white;
            }
        }

        void OnGUI()
        {
            if (!tracking || (!targetLocked && Time.time >= activeHintUntil) || Event.current.type != EventType.Repaint)
                return;

            var camera = Camera.main;
            if (camera == null)
                return;

            Vector3 eye = camera.transform.position;
            Vector3 target = activeHintTarget;
            Vector3 delta = target - eye;
            float distance = delta.magnitude;
            if (distance <= 0.01f)
                return;

            EnsureStyles();
            DrawCompass(camera, delta, distance);
            if (targetLocked || distance <= RevealDistance)
                DrawRevealMarker(camera, target, distance);
        }

        static float CellSize()
        {
            if (hintPlugin == null || trackedWorld == null) return 1f;
            var terrain = hintPlugin.grid.Invoke(trackedWorld, null);
            var field = AccessTools.Field(terrain.GetType(), "CellSize");
            return field == null ? 1f : (float)field.GetValue(terrain);
        }

        static void DrawCompass(Camera camera, Vector3 delta, float distance)
        {
            Vector3 toTarget = delta.normalized;
            Vector3 cameraForward = camera.transform.forward;
            Vector3 cameraRight = camera.transform.right;
            float horizontalX = Vector3.Dot(cameraRight, toTarget);
            float horizontalY = Vector3.Dot(cameraForward, toTarget);
            float angle = Mathf.Atan2(horizontalX, horizontalY) * Mathf.Rad2Deg;
            float vertical = delta.y;

            string[] arrows = { "↑", "↗", "→", "↘", "↓", "↙", "←", "↖" };
            int sector = (Mathf.RoundToInt(angle / 45f) + 8) % 8;
            string arrow = arrows[sector];

            string verticalHint = vertical > 1.2f ? " ↑" : vertical < -1.2f ? " ↓" : "";
            string text = string.Format("Blueprint {0}{1}   {2:0.0} m", arrow, verticalHint, distance);

            Rect rect = new Rect((Screen.width - 240) * 0.5f, 18f, 240f, 36f);
            var oldColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.70f);
            GUI.Box(rect, GUIContent.none);
            GUI.color = oldColor;
            GUI.Label(rect, text, boxStyle);
        }

        static void DrawRevealMarker(Camera camera, Vector3 target, float distance)
        {
            Vector3 point = camera.WorldToScreenPoint(target);
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            float mx = Mathf.Min(70f, cx * 0.5f);
            float my = Mathf.Min(65f, cy * 0.5f);
            float x = point.x;
            float y = Screen.height - point.y;
            bool behind = point.z <= 0f;
            bool edge = behind || x < mx || x > Screen.width - mx ||
                y < my || y > Screen.height - my;
            Vector2 direction = Vector2.zero;
            if (edge)
            {
                Vector3 local = camera.transform.InverseTransformPoint(target);
                direction = new Vector2(local.x, -local.y);
                // Directly behind the camera: use the bottom edge as a turn-around cue.
                if (direction.sqrMagnitude < 0.000001f) direction = Vector2.down * -1f;
                direction.Normalize();
                float sx = (cx - mx) / Mathf.Max(Mathf.Abs(direction.x), 0.00001f);
                float sy = (cy - my) / Mathf.Max(Mathf.Abs(direction.y), 0.00001f);
                float scale = Mathf.Min(sx, sy);
                x = cx + direction.x * scale;
                y = cy + direction.y * scale;
            }
            var cyan = new Color(0.35f, 0.95f, 1f, 0.95f);
            DrawRing(x, y, 22f, 2f, cyan);
            DrawLine(x - 12f, y, x + 12f, y, 2f, cyan);
            DrawLine(x, y - 12f, x, y + 12f, 2f, cyan);
            if (edge)
            {
                Vector2 side = new Vector2(-direction.y, direction.x);
                Vector2 tip = new Vector2(x, y) + direction * 17f;
                Vector2 basePoint = tip - direction * 12f;
                DrawLine(tip.x, tip.y, basePoint.x + side.x * 7f, basePoint.y + side.y * 7f, 3f, cyan);
                DrawLine(tip.x, tip.y, basePoint.x - side.x * 7f, basePoint.y - side.y * 7f, 3f, cyan);
            }
            GUI.Label(new Rect(x - 65f, y - 42f, 130f, 20f), behind ? "BLUEPRINT (BACK)" : "BLUEPRINT", markerStyle);
            GUI.Label(new Rect(x - 55f, y + 18f, 110f, 20f), string.Format("{0:0.0} m", distance), labelStyle);
        }

        static void DrawRing(float centerX, float centerY, float radius, float thickness, Color color)
        {
            int segments = 28;
            float step = Mathf.PI * 2f / segments;
            for (int i = 0; i < segments; i++)
            {
                float a1 = i * step;
                float a2 = (i + 1) * step;
                float x1 = centerX + Mathf.Cos(a1) * radius;
                float y1 = centerY + Mathf.Sin(a1) * radius;
                float x2 = centerX + Mathf.Cos(a2) * radius;
                float y2 = centerY + Mathf.Sin(a2) * radius;
                DrawLine(x1, y1, x2, y2, thickness, color);
            }
        }

        static void DrawLine(float x1, float y1, float x2, float y2, float thickness, Color color)
        {
            Matrix4x4 matrix = GUI.matrix;
            Color oldColor = GUI.color;
            float angle = Mathf.Atan2(y2 - y1, x2 - x1) * Mathf.Rad2Deg;
            float length = Mathf.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
            GUI.color = color;
            GUIUtility.RotateAroundPivot(angle, new Vector2(x1, y1));
            GUI.DrawTexture(new Rect(x1, y1 - thickness * 0.5f, length, thickness), pixel);
            GUI.matrix = matrix;
            GUI.color = oldColor;
        }
    }
}

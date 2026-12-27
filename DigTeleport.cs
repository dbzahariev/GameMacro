using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("gamemacro.dig.teleport", "DIG Teleport Stations", "0.1.5")]
public sealed class DigTeleport : BaseUnityPlugin
{
    [Serializable]
    public sealed class Stations
    {
        public bool hasBase;
        public bool hasMine;
        public Vector3 basePosition;
        public Vector3 minePosition;
    }

    static bool soloRequested;
    static DigTeleport plugin;
    Harmony harmony;
    Type saver, motorType, avatarType, treeType;
    MethodInfo teleport, count, remove, add, save;
    ConfigEntry<int> woodCost;
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    bool placeWasDown, travelWasDown;

    static bool IsDown(int key)
    {
        return (GetAsyncKeyState(key) & 0x8000) != 0;
    }
    Stations stations;
    string stationPath;
    GameObject baseMarker, mineMarker;
    string message;
    float messageUntil;
    float travelAllowedAt;
    bool hadWorld;
    float nextSupportCheck;
    Material padMaterial;

    // Position telemetry for the desktop overlay, independent of station placement.
    string coordinatesPath;
    float nextCoordinatesWrite;
    bool coordinatesPublished;
    bool coordinatesErrorLogged;

    void Awake()
    {
        plugin = this;
        try
        {
            saver = RequireType("DigDeliver.GameSaver");
            motorType = RequireType("DigDeliver.PlayerMotor");
            avatarType = RequireType("DigDeliver.PlayerAvatar");
            treeType = RequireType("DigDeliver.TreeState");
            var inventoryType = RequireType("DigDeliver.PlayerInventory");
            var itemType = RequireType("DigDeliver.ItemDefinition");
            teleport = RequireMethod(motorType, "Teleport", typeof(Vector3));
            count = RequireMethod(inventoryType, "Count", itemType);
            remove = RequireMethod(inventoryType, "ServerRemove", itemType, typeof(int));
            add = RequireMethod(inventoryType, "ServerTryAdd", itemType, typeof(int));
            save = RequireMethod(saver, "SaveIfHost", typeof(bool));
            stationPath = Path.Combine(Path.GetDirectoryName((string)Get(saver, null, "SavePath")), "dig-teleport-stations.txt");
            woodCost = Config.Bind("Stations", "WoodPerStation", 10,
                new ConfigDescription("Wood consumed for each initial placement.", new AcceptableValueRange<int>(1, 999)));

            var singlePlayer = RequireType("DigDeliver.Lobby.SinglePlayer");
            var play = AccessTools.Method(singlePlayer, "PlayAsync");
            if (play == null)
                throw new MissingMethodException(singlePlayer.FullName, "PlayAsync");
            harmony = new Harmony("gamemacro.dig.teleport");
            harmony.Patch(play, prefix: new HarmonyMethod(typeof(DigTeleport), "EnterSolo"));
            harmony.Patch(RequireMethod(saver, "StartNewWorld"), postfix: new HarmonyMethod(typeof(DigTeleport), "ResetStations"));
            Logger.LogInfo("DIG Teleport Stations is ready.");
        }
        catch (Exception error)
        {
            if (harmony != null)
                harmony.UnpatchSelf();
            Logger.LogError(error);
            enabled = false;
        }
    }

    static Type RequireType(string name)
    {
        var type = AccessTools.TypeByName(name);
        if (type == null)
            throw new TypeLoadException(name);
        return type;
    }

    static MethodInfo RequireMethod(Type type, string name, params Type[] parameters)
    {
        var method = AccessTools.Method(type, name, parameters);
        if (method == null)
            throw new MissingMethodException(type.FullName, name);
        return method;
    }

    static object Get(Type type, object instance, string property)
    {
        var getter = AccessTools.PropertyGetter(type, property);
        if (getter == null)
            throw new MissingMemberException(type.FullName, property);
        return getter.Invoke(instance, null);
    }

    static void EnterSolo()
    {
        soloRequested = true;
    }

    static void ResetStations()
    {
        if (plugin == null)
            return;
        try
        {
            File.Delete(plugin.stationPath);
            plugin.stations = null;
            plugin.ClearCoordinates();
            plugin.ClearMarkers();
        }
        catch (Exception error)
        {
            plugin.Logger.LogError(error);
            plugin.enabled = false;
        }
    }

    void Update()
    {
        if (!soloRequested)
        {
            ClearCoordinates();
            return;
        }
        try
        {
            UpdateSolo();
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            Notify("Teleport paused. See BepInEx log.");
            soloRequested = false;
            stations = null;
            ClearCoordinates();
            ClearMarkers();
        }
    }

    void UpdateSolo()
    {
        if (!(bool)Get(saver, null, "WorldReady") || !(bool)Get(saver, null, "IsHost"))
        {
            ClearCoordinates();
            if (hadWorld)
            {
                hadWorld = soloRequested = false;
                stations = null;
                ClearMarkers();
            }
            return;
        }

        var avatar = Get(avatarType, null, "Local") as Component;
        var motor = Get(motorType, null, "Local") as Component;
        var players = Get(avatarType, null, "All") as ICollection;
        if (avatar == null || motor == null || players == null || players.Count != 1)
        {
            ClearCoordinates();
            ClearMarkers();
            return;
        }

        hadWorld = true;
        PublishCoordinates(motor.transform.position);
        if (stations == null)
            stations = File.Exists(stationPath) ? DecodeStations(File.ReadAllLines(stationPath)) : new Stations();
        if (stations == null)
            throw new InvalidDataException("Invalid station data.");

        var controller = motor.GetComponent<CharacterController>();
        if (controller != null && Time.unscaledTime >= nextSupportCheck)
        {
            nextSupportCheck = Time.unscaledTime + 0.5f;
            RemoveUnsupportedStations(controller);
        }
        RefreshMarkers();
        bool placeDown = IsDown(0x78);
        bool travelDown = IsDown(0x45);
        bool placePressed = placeDown && !placeWasDown;
        bool travelPressed = travelDown && !travelWasDown;
        placeWasDown = placeDown;
        travelWasDown = travelDown;
        if (!Application.isFocused || Cursor.lockState != CursorLockMode.Locked)
            return;
        if (placePressed)
        {
            bool selectBase = IsDown(0x11);
            bool selectMine = IsDown(0x10);
            // Exactly Ctrl+F9 or Shift+F9. Plain F9 and other combinations do nothing.
            if (!IsDown(0x12) && selectBase != selectMine)
            {
                if (controller != null)
                    RemoveUnsupportedStations(controller);
                Place(avatar, motor, selectBase);
            }
        }
        if (travelPressed)
            Travel(motor);
    }

    void PublishCoordinates(Vector3 position)
    {
        if (Time.unscaledTime < nextCoordinatesWrite)
            return;
        nextCoordinatesWrite = Time.unscaledTime + 0.25f;
        try
        {
            if (coordinatesPath == null)
            {
                int pid;
                using (var process = System.Diagnostics.Process.GetCurrentProcess())
                    pid = process.Id;
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro");
                Directory.CreateDirectory(folder);
                coordinatesPath = Path.Combine(folder, "coordinates-" + pid + ".txt");
            }
            // Cast truncates toward zero: -3.78 -> -3, not -4.
            string data = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}", DateTime.UtcNow.Ticks, (int)position.x, (int)position.y, (int)position.z);
            string temporary = coordinatesPath + ".tmp";
            File.WriteAllText(temporary, data);
            if (File.Exists(coordinatesPath))
                File.Replace(temporary, coordinatesPath, null);
            else
                File.Move(temporary, coordinatesPath);
            coordinatesPublished = true;
            coordinatesErrorLogged = false;
        }
        catch (Exception error)
        {
            // Telemetry must never interrupt the teleport or change its state.
            if (!coordinatesErrorLogged)
                Logger.LogWarning("GameMacro coordinates: " + error.Message);
            coordinatesErrorLogged = true;
        }
    }

    void ClearCoordinates()
    {
        if (coordinatesPath == null || !coordinatesPublished)
            return;
        try
        {
            File.Delete(coordinatesPath);
            coordinatesPublished = false;
            nextCoordinatesWrite = 0f;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void Place(Component avatar, Component motor, bool baseSlot)
    {
        var controller = motor.GetComponent<CharacterController>();
        Vector3 position = motor.transform.position;
        if (controller == null || !controller.isGrounded || !HasSupport(position, controller))
        {
            Notify("Stand on solid ground to place a station.");
            return;
        }
        bool relocate = baseSlot ? stations.hasBase : stations.hasMine;
        bool otherExists = baseSlot ? stations.hasMine : stations.hasBase;
        Vector3 other = baseSlot ? stations.minePosition : stations.basePosition;
        if (otherExists && Vector3.Distance(position, other) < 5f)
        {
            Notify("Keep at least 5 m between stations.");
            return;
        }

        var next = new Stations {
            hasBase = stations.hasBase || baseSlot,
            hasMine = stations.hasMine || !baseSlot,
            basePosition = baseSlot ? position : stations.basePosition,
            minePosition = baseSlot ? stations.minePosition : position
        };

        object inventory = null;
        object wood = null;
        int price = woodCost.Value;
        if (!relocate)
        {
            inventory = Get(avatarType, avatar, "Inventory");
            if (inventory == null)
            {
                Notify("Your backpack is not available yet.");
                return;
            }

            var trees = Get(treeType, null, "Instance") as Component;
            wood = trees == null ? null : Get(treeType, trees, "WoodItem");
            if (wood == null)
            {
                Notify("The world's wood resource is not available yet.");
                return;
            }
            if ((int)count.Invoke(inventory, new object[] { wood }) < price ||
                !(bool)remove.Invoke(inventory, new object[] { wood, price }))
            {
                Notify("A station costs " + price + " Wood from your backpack.");
                return;
            }
        }

        try
        {
            WriteStations(next);
        }
        catch
        {
            if (!relocate && !(bool)add.Invoke(inventory, new object[] { wood, price }))
                Logger.LogError("The station could not be saved and the Wood refund failed.");
            throw;
        }
        stations = next;
        ClearMarkers();
        if (!relocate)
            save.Invoke(null, new object[] { true });
        Notify((baseSlot ? "Base station" : "Mining station") + (relocate ? " moved for free." : " placed."));
    }

    static bool HasSupport(Vector3 position, CharacterController controller)
    {
        Vector3 center = position + controller.transform.TransformVector(controller.center);
        foreach (var hit in Physics.RaycastAll(center, Vector3.down, controller.height * 0.5f + 0.3f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider != null && hit.collider.GetComponentInParent<CharacterController>() == null &&
                hit.normal.y > 0.3f)
                return true;
        }
        return false;
    }

    void RemoveUnsupportedStations(CharacterController controller)
    {
        Vector3 position = controller.transform.position;
        // Only invalidate nearby stations, where terrain colliders are expected to be loaded.
        bool baseLost = stations.hasBase && (position - stations.basePosition).sqrMagnitude <= 144f &&
            !HasSupport(stations.basePosition, controller);
        bool mineLost = stations.hasMine && (position - stations.minePosition).sqrMagnitude <= 144f &&
            !HasSupport(stations.minePosition, controller);
        if (!baseLost && !mineLost)
            return;

        var next = new Stations {
            hasBase = stations.hasBase && !baseLost, hasMine = stations.hasMine && !mineLost,
            basePosition = stations.basePosition, minePosition = stations.minePosition
        };
        WriteStations(next);
        stations = next;
        ClearMarkers();
        Notify("Station lost its floor. Replacement costs " + woodCost.Value + " Wood.");
    }

    void WriteStations(Stations next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(stationPath));
        string temporary = stationPath + ".tmp";
        File.WriteAllLines(temporary, new[] {
            next.hasBase ? EncodePosition(next.basePosition) : "-",
            next.hasMine ? EncodePosition(next.minePosition) : "-"
        });
        if (File.Exists(stationPath))
            File.Replace(temporary, stationPath, null);
        else
            File.Move(temporary, stationPath);
    }

    static string EncodePosition(Vector3 position)
    {
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:R}|{1:R}|{2:R}",
            position.x, position.y, position.z);
    }

    static Vector3 DecodePosition(string line)
    {
        string[] parts = line.Split('|');
        if (parts.Length != 3)
            throw new InvalidDataException("Invalid station position.");
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var position = new Vector3(float.Parse(parts[0], culture), float.Parse(parts[1], culture), float.Parse(parts[2], culture));
        if (float.IsNaN(position.sqrMagnitude) || float.IsInfinity(position.sqrMagnitude))
            throw new InvalidDataException("Invalid station position.");
        return position;
    }

    static Stations DecodeStations(string[] lines)
    {
        if (lines.Length < 1 || lines.Length > 2)
            throw new InvalidDataException("Invalid station file.");
        bool hasBase = lines[0] != "-";
        bool hasMine = lines.Length == 2 && lines[1] != "-";
        return new Stations {
            hasBase = hasBase, hasMine = hasMine,
            basePosition = hasBase ? DecodePosition(lines[0]) : Vector3.zero,
            minePosition = hasMine ? DecodePosition(lines[1]) : Vector3.zero
        };
    }

    void Travel(Component motor)
    {
        if (!stations.hasBase || !stations.hasMine || Time.unscaledTime < travelAllowedAt)
            return;
        var position = motor.transform.position;
        Vector3 destination;
        if (Vector3.Distance(position, stations.basePosition) <= 2f)
            destination = stations.minePosition;
        else if (Vector3.Distance(position, stations.minePosition) <= 2f)
            destination = stations.basePosition;
        else
            return;

        var controller = motor.GetComponent<CharacterController>();
        if (controller == null)
            return;
        Vector3 center = destination + motor.transform.TransformVector(controller.center);
        float radius = Mathf.Max(0.05f, controller.radius - 0.025f);
        float half = Mathf.Max(0f, controller.height * 0.5f - controller.radius);
        if (Physics.CheckCapsule(center - Vector3.up * half, center + Vector3.up * half,
            radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
            !HasSupport(destination, controller))
        {
            Notify("The destination is obstructed or has no floor.");
            return;
        }

        teleport.Invoke(motor, new object[] { destination });
        travelAllowedAt = Time.unscaledTime + 0.75f;
        Notify("Teleported.");
    }

    void RefreshMarkers()
    {
        bool createBase = stations.hasBase && baseMarker == null;
        bool createMine = stations.hasMine && mineMarker == null;
        if (padMaterial == null && (createBase || createMine))
            padMaterial = CreatePadMaterial();

        if (createBase)
            baseMarker = CreateMarker("Base teleport", stations.basePosition, new Color(0.27f, 0.72f, 0.79f), padMaterial);
        if (createMine)
            mineMarker = CreateMarker("Mining teleport", stations.minePosition, new Color(0.92f, 0.59f, 0.29f), padMaterial);
    }

    static GameObject CreateMarker(string name, Vector3 position, Color color, Material material)
    {
        var marker = new GameObject(name);
        marker.transform.position = position + Vector3.up * 0.035f;
        if (material == null)
            return marker;

        AddPadPart(marker, "Outer bevel", new Vector3(0f, 0.018f, 0f),
            new Vector3(1.05f, 0.024f, 1.05f), material, new Color(0.18f, 0.19f, 0.20f));
        AddPadPart(marker, "Colored rim", new Vector3(0f, 0.044f, 0f),
            new Vector3(0.94f, 0.009f, 0.94f), material, color);
        AddPadPart(marker, "Inset plate", new Vector3(0f, 0.058f, 0f),
            new Vector3(0.78f, 0.012f, 0.78f), material, new Color(0.24f, 0.25f, 0.26f));

        for (int direction = -1; direction <= 1; direction += 2)
            AddPadPart(marker, "Indicator", new Vector3(direction * 0.095f, 0.072f, 0f),
                new Vector3(0.055f, 0.006f, 0.17f), material, color, PrimitiveType.Cube);
        return marker;
    }

    static void AddPadPart(GameObject marker, string name, Vector3 offset, Vector3 size,
        Material material, Color color, PrimitiveType shape = PrimitiveType.Cylinder)
    {
        var part = GameObject.CreatePrimitive(shape);
        part.name = name;
        part.transform.SetParent(marker.transform, false);
        part.transform.localPosition = offset;
        part.transform.localScale = size;
        part.GetComponent<Collider>().enabled = false;
        var renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        var properties = new MaterialPropertyBlock();
        foreach (string property in new[] { "_BaseColor", "_UnlitColor", "_Color" })
            if (material.HasProperty(property))
                properties.SetColor(property, color);
        renderer.SetPropertyBlock(properties);
    }

    static Material CreatePadMaterial()
    {
        Shader shader = null;
        int bestPriority = int.MaxValue;
        foreach (var mesh in UnityEngine.Object.FindObjectsByType<MeshRenderer>())
        {
            if (!mesh.enabled)
                continue;

            foreach (var candidate in mesh.sharedMaterials)
            {
                if (candidate == null || candidate.shader == null || !candidate.shader.isSupported ||
                    candidate.renderQueue > 2500)
                    continue;

                string name = candidate.shader.name.ToLowerInvariant();
                if (name.Contains("hidden/") || name.Contains("grass") || name.Contains("foliage") ||
                    name.Contains("vegetation") || name.Contains("terrain") || name.Contains("wind") ||
                    name.Contains("leaf") || name.Contains("leaves") || name.Contains("tree") ||
                    name.Contains("water") || name.Contains("decal"))
                    continue;
                if (!candidate.HasProperty("_BaseColor") && !candidate.HasProperty("_UnlitColor") &&
                    !candidate.HasProperty("_Color"))
                    continue;

                int priority = name.Contains("unlit") ? 0 :
                    name.EndsWith("/lit", StringComparison.Ordinal) ||
                    name.EndsWith("/simple lit", StringComparison.Ordinal) || name == "standard" ? 1 : 2;
                if (priority >= bestPriority)
                    continue;
                shader = candidate.shader;
                bestPriority = priority;
            }
        }

        if (shader == null)
            return null;

        // Start from shader defaults so neither pad inherits scene textures, keywords or animation settings.
        var material = new Material(shader);
        foreach (string property in new[] { "_BaseMap", "_BaseColorMap", "_UnlitColorMap", "_MainTex" })
            if (material.HasProperty(property))
                material.SetTexture(property, Texture2D.whiteTexture);
        return material;
    }

    void ClearMarkers()
    {
        if (baseMarker != null) Destroy(baseMarker);
        if (mineMarker != null) Destroy(mineMarker);
        baseMarker = mineMarker = null;
    }

    void Notify(string text)
    {
        message = text;
        messageUntil = Time.unscaledTime + 4f;
    }

    void OnGUI()
    {
        DrawFallbackMarker(baseMarker);
        DrawFallbackMarker(mineMarker);
        if (Time.unscaledTime < messageUntil)
            GUI.Box(new Rect(16, 56, 455, 28), message);
    }

    static void DrawFallbackMarker(GameObject marker)
    {
        if (marker == null || marker.transform.childCount != 0)
            return;
        var camera = Camera.main;
        if (camera == null || (camera.transform.position - marker.transform.position).sqrMagnitude > 25f)
            return;
        Vector3 point = camera.WorldToScreenPoint(marker.transform.position);
        if (point.z > 0 && !Physics.Linecast(camera.transform.position, marker.transform.position,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            GUI.Box(new Rect(point.x - 65, Screen.height - point.y - 25, 130, 25), marker.name);
    }

    void OnDestroy()
    {
        ClearCoordinates();
        ClearMarkers();
        if (padMaterial != null) Destroy(padMaterial);
        if (harmony != null)
            harmony.UnpatchSelf();
        if (plugin == this)
            plugin = null;
    }
}

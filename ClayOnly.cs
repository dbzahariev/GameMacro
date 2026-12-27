using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;

[BepInPlugin("gamemacro.dig.clayonly", "GameMacro Clay Only", "1.3.0")]
public sealed class ClayOnly : BaseUnityPlugin
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro");
    static readonly string Flag = Path.Combine(Folder, "clay-only.enabled");
    static readonly string DirtFlag = Path.Combine(Folder, "clay-include-dirt.enabled");
    static readonly string GoldFlag = Path.Combine(Folder, "clay-include-gold.enabled");
    static readonly string LuckyFlag = Path.Combine(Folder, "clay-include-lucky.enabled");
    static readonly string BreakAllFlag = Path.Combine(Folder, "clay-break-all.enabled");
    static object clay, dirt;
    static MethodInfo databaseInstance, databaseNode, databaseBlock, databaseItem, worldGrid, gridAux, nodeIsGold, itemIsGold;
    static FieldInfo nodeLucky, nodeBlueprint, blockDrop, itemId, dropRecords, dropItem;
    static ClayOnly plugin;
    static bool loggedRuntimeError;
    Harmony harmony;

    void Awake()
    {
        plugin = this;
        harmony = new Harmony("gamemacro.dig.clayonly");
        try
        {
            var world = RequireType("WorldState");
            var mines = RequireType("MineState");
            var blocks = RequireType("BlockId");
            var database = RequireType("GameDatabase");
            var grid = RequireType("VoxelGrid");
            var node = RequireType("NodeDefinition");
            var item = RequireType("ItemDefinition");
            var drops = RequireType("DropState");
            var record = RequireType("DropRecord");
            clay = Enum.Parse(blocks, "Clay");
            dirt = Enum.Parse(blocks, "Dirt");
            databaseInstance = Find(database, "get_Instance");
            databaseNode = Find(database, "Node", typeof(int));
            databaseBlock = Find(database, "Block", blocks);
            databaseItem = Find(database, "Item", typeof(int));
            worldGrid = Find(world, "get_Grid");
            gridAux = Find(grid, "GetAux", typeof(int));
            nodeIsGold = Find(node, "get_IsGoldBag");
            itemIsGold = Find(item, "get_IsGoldBag");
            nodeLucky = RequireField(node, "lucky");
            nodeBlueprint = RequireField(node, "blueprint");
            blockDrop = RequireField(RequireType("BlockDefinition"), "drop");
            itemId = RequireField(item, "id");
            dropRecords = RequireField(drops, "_drops");
            dropItem = RequireField(record, "item");
            // Resolve every target before installing any patch.
            var hitBlock = Find(world, "HitBlock", typeof(int), blocks, RequireType("ToolType"), RequireExternal("PurrNet.PlayerID"), typeof(bool));
            var hitNode = Find(world, "HitNode", typeof(int), RequireType("ToolType"), RequireExternal("PurrNet.PlayerID"));
            var hitMine = Find(mines, "RequestHitMine_Original_0", typeof(ushort), RequireExternal("PurrNet.RPCInfo"));
            var explode = Find(world, "ServerExplode", RequireExternal("UnityEngine.Vector3"), typeof(float));
            var collect = Find(drops, "RequestCollect_Original_0", typeof(uint), RequireExternal("PurrNet.RPCInfo"));
            var catchDrop = Find(drops, "ServerCatch", typeof(uint), RequireType("PlayerAvatar"));
            Patch(hitBlock, "AllowBlock");
            Patch(hitNode, "AllowNode");
            Patch(hitMine, "AllowOther");
            Patch(explode, "AllowOther");
            Patch(collect, "AllowDrop");
            Patch(catchDrop, "AllowDrop");
            Logger.LogInfo("GameMacro Clay Only 1.3.0 ready: DIG node and drop filters installed.");
        }
        catch (Exception error)
        {
            harmony.UnpatchSelf();
            Logger.LogError("Clay filter not installed: " + error);
        }
    }

    static Type RequireExternal(string name)
    {
        var type = AccessTools.TypeByName(name);
        if (type == null) throw new InvalidOperationException("Missing type: " + name);
        return type;
    }
    static Type RequireType(string name) { return RequireExternal("DigDeliver." + name); }
    static MethodInfo Find(Type type, string name, params Type[] parameters)
    {
        var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, parameters, null);
        if (method == null) throw new MissingMethodException(type.FullName, name);
        return method;
    }
    static FieldInfo RequireField(Type type, string name)
    {
        var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (field == null) throw new MissingFieldException(type.FullName, name);
        return field;
    }
    void Patch(MethodInfo method, string prefix)
    {
        harmony.Patch(method, prefix: new HarmonyMethod(typeof(ClayOnly).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)));
    }
    static void RuntimeError(Exception error)
    {
        if (loggedRuntimeError) return;
        loggedRuntimeError = true;
        if (plugin != null) plugin.Logger.LogError("Clay filter blocked an unresolved target: " + error);
    }
    static bool AllowBlock(object[] __args)
    {
        if (!File.Exists(Flag)) return true;
        return File.Exists(BreakAllFlag) || clay.Equals(__args[1]) || (File.Exists(DirtFlag) && dirt.Equals(__args[1]));
    }
    static bool AllowNode(object __instance, int __0)
    {
        if (!File.Exists(Flag)) return true;
        try
        {
            object db = databaseInstance.Invoke(null, null);
            object grid = worldGrid.Invoke(__instance, null);
            int aux = Convert.ToInt32(gridAux.Invoke(grid, new object[] { __0 }));
            object def = databaseNode.Invoke(db, new object[] { aux });
            if (def == null) return false;
            // Special nodes trigger rewards rather than ordinary mining. Leave them intact unless permitted.
            if (nodeBlueprint.GetValue(def) != null) return false;
            if ((bool)nodeLucky.GetValue(def)) return File.Exists(LuckyFlag);
            if ((bool)nodeIsGold.Invoke(def, null)) return File.Exists(GoldFlag);
            return File.Exists(BreakAllFlag);
        }
        catch (Exception error) { RuntimeError(error); return false; }
    }
    static bool IsBlockDrop(object db, object block, ushort id)
    {
        object def = databaseBlock.Invoke(db, new object[] { block });
        if (def == null) return false;
        object item = blockDrop.GetValue(def);
        return item != null && Convert.ToUInt16(itemId.GetValue(item)) == id;
    }
    static bool AllowDrop(object __instance, uint __0)
    {
        if (!File.Exists(Flag)) return true;
        try
        {
            var records = dropRecords.GetValue(__instance) as IDictionary;
            if (records == null || !records.Contains(__0)) return false;
            ushort id = Convert.ToUInt16(dropItem.GetValue(records[__0]));
            object db = databaseInstance.Invoke(null, null);
            object item = databaseItem.Invoke(db, new object[] { (int)id });
            if (item == null) return false;
            if ((bool)itemIsGold.Invoke(item, null)) return File.Exists(GoldFlag);
            return IsBlockDrop(db, clay, id) || (File.Exists(DirtFlag) && IsBlockDrop(db, dirt, id));
        }
        catch (Exception error) { RuntimeError(error); return false; }
    }
    // Explosions bypass HitBlock/HitNode and can open unselected special nodes.
    // Keep the original Clay-only protection even when ordinary break-all is enabled.
    static bool AllowOther() { return !File.Exists(Flag); }
}

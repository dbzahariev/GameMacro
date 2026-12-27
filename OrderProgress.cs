using System;
using System.Collections;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using HarmonyLib;

// Read-only change to the task HUD. The game's actual delivery state is untouched.
[BepInPlugin("gamemacro.dig.orderprogress", "GameMacro Order Progress", "1.0.0")]
public sealed class OrderProgress : BaseUnityPlugin
{
    static FieldInfo pool, itemId;
    static MethodInfo have, host, ready, players;
    static OrderProgress instance;
    static bool reported;
    static readonly string DisabledFlag=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro", "order-progress.disabled");
    Harmony harmony;

    void Awake()
    {
        instance = this;
        try
        {
            Type view = AccessTools.TypeByName("DigDeliver.TasksView");
            Type item = AccessTools.TypeByName("DigDeliver.ItemDefinition");
            Type order = AccessTools.TypeByName("DigDeliver.OrderRecord");
            Type saver = AccessTools.TypeByName("DigDeliver.GameSaver");
            Type avatar = AccessTools.TypeByName("DigDeliver.PlayerAvatar");
            pool = AccessTools.Field(view, "_pool");
            itemId = AccessTools.Field(item, "id");
            have = AccessTools.Method(order, "Have", new[] { typeof(int) });
            host = AccessTools.PropertyGetter(saver, "IsHost");
            ready = AccessTools.PropertyGetter(saver, "WorldReady");
            players = AccessTools.PropertyGetter(avatar, "All");
            MethodInfo fill = AccessTools.Method(view, "Fill", new[] { avatar });
            if (pool == null || itemId == null || have == null || host == null || ready == null || players == null || fill == null)
                throw new MissingMemberException("Order progress API not found");
            IList<LocalVariableInfo> locals = fill.GetMethodBody().LocalVariables;
            if (locals.Count <= 8 || locals[7].LocalType != item || locals[8].LocalType != typeof(int) || have.ReturnType != typeof(int))
                throw new InvalidOperationException("Unexpected task HUD layout; leaving original unchanged");
            harmony = new Harmony("gamemacro.dig.orderprogress");
            harmony.Patch(fill, transpiler: new HarmonyMethod(typeof(OrderProgress), "PatchFill"));
            Logger.LogInfo("Order progress HUD patch installed (singleplayer, read-only).");
        }
        catch (Exception ex)
        {
            if (harmony != null) harmony.UnpatchSelf();
            Logger.LogWarning("Order progress disabled: " + ex);
        }
    }

    // Fill uses Have twice: first to compute outstanding deliveries, then to
    // format the visible counter. Change only the second call. The original
    // subsequent Take() reserves stock in the shared HUD pool for this line.
    static IEnumerable<CodeInstruction> PatchFill(IEnumerable<CodeInstruction> instructions)
    {
        List<CodeInstruction> code = new List<CodeInstruction>(instructions);
        List<int> hits = new List<int>();
        for (int i = 0; i < code.Count; i++)
            if ((code[i].opcode == OpCodes.Call || code[i].opcode == OpCodes.Callvirt) && Equals(code[i].operand, have)) hits.Add(i);
        if (hits.Count != 2 || hits[1] + 1 >= code.Count || code[hits[1] + 1].opcode != OpCodes.Box || !Equals(code[hits[1] + 1].operand, typeof(int)))
            throw new InvalidOperationException("Unexpected order counter instructions; leaving original unchanged");
        code.InsertRange(hits[1] + 1, new[] {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldloc_S, (byte)7),
            new CodeInstruction(OpCodes.Ldloc_S, (byte)8),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(OrderProgress), "DisplayHave"))
        });
        return code;
    }

    public static int DisplayHave(int delivered, object view, object item, int remaining)
    {
        try
        {
            if (File.Exists(DisabledFlag)) return delivered;
            if (!(bool)ready.Invoke(null, null) || !(bool)host.Invoke(null, null)) return delivered;
            ICollection connected = players.Invoke(null, null) as ICollection;
            if (connected == null || connected.Count != 1) return delivered;
            // Native pool includes backpack, unlocked shared chests and eligible carts.
            // Do not mutate it: native Take immediately afterwards handles reservations.
            IDictionary stock = pool.GetValue(view) as IDictionary;
            object id = itemId.GetValue(item);
            if (stock == null || !stock.Contains(id)) return delivered;
            int available = Convert.ToInt32(stock[id]);
            return delivered + Math.Min(Math.Max(0, available), Math.Max(0, remaining));
        }
        catch (Exception ex)
        {
            if (!reported && instance != null) { reported = true; instance.Logger.LogWarning("Order progress counter: " + ex); }
            return delivered;
        }
    }

    void OnDestroy()
    {
        if (harmony != null) harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }
}

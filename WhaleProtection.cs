using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using BepInEx;
using HarmonyLib;

[BepInPlugin("gamemacro.bwl.whaleprotection", "GameMacro Whale Protection", "0.1.0")]
public sealed class WhaleProtection : BaseUnityPlugin
{
    const string Id = "gamemacro.bwl.whaleprotection";
    const string AssemblyHash = "f4582a8c9b93df4465640677ed6a8b23a5fb38418e5f70996df75e31c890cb7e";
    const string AreaHash = "067be59f31b9b55506e4dd0a8adeba375f67f051662a1a5b40fdce4bd6147d83";
    const string UpdateHash = "c246af2c679a25c148e2a83ca8eeaf97f49cfaea8064ff08008832e797d79766";
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro");
    static readonly string Flag = Path.Combine(Folder, "bwl-whale-protection.enabled");
    static readonly string State = Path.Combine(Folder, "bwl-whale-protection.status");
    Harmony harmony;

    void Awake()
    {
        try
        {
            if (!File.Exists(Flag)) { Publish("disabled"); Logger.LogInfo("Whale damage: vanilla (protection disabled)."); return; }
            var game = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "Assembly-CSharp");
            using (var stream = File.OpenRead(game.Location))
            using (var sha = SHA256.Create())
                Require(HashText(sha.ComputeHash(stream)) == AssemblyHash, "Unsupported game assembly; protection NOT applied.");
            var planet = game.GetType("PlanetComponent", true);
            var whale = game.GetType("SpaceWhaleComponent", true);
            var area = FindVerified(planet, "DestroyArea", AreaHash);
            var update = FindVerified(whale, "Update", UpdateHash);
            harmony = new Harmony(Id);
            // Install both patches before reporting success. Remove both on any failure.
            harmony.Patch(area, transpiler: new HarmonyMethod(typeof(WhaleProtection).GetMethod("ProtectArea", BindingFlags.NonPublic | BindingFlags.Static)));
            harmony.Patch(update, transpiler: new HarmonyMethod(typeof(WhaleProtection).GetMethod("ProtectWholePlanet", BindingFlags.NonPublic | BindingFlags.Static)));
            Publish("enabled");
            Logger.LogInfo("Whale damage protection 0.1.0 ACTIVE. Aegis and tutorial unchanged. Restart game to toggle.");
        }
        catch (Exception ex)
        {
            if (harmony != null) { try { harmony.UnpatchSelf(); } catch (Exception rollback) { Logger.LogError(rollback); } }
            Publish("error");
            Logger.LogError("Whale damage protection FAILED; see exception. " + ex);
        }
    }

    static void Publish(string status)
    {
        try { Directory.CreateDirectory(Folder); File.WriteAllText(State, Process.GetCurrentProcess().Id + "|" + status); }
        catch (IOException) {} catch (UnauthorizedAccessException) {}
    }

    static string HashText(byte[] hash) { return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant(); }
    static void Require(bool good, string message) { if (!good) throw new InvalidOperationException(message); }
    static MethodInfo FindVerified(Type type, string name, string hash)
    {
        var matches = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(m => m.Name == name && m.GetMethodBody() != null).Where(m => {
                using (var sha = SHA256.Create()) return HashText(sha.ComputeHash(m.GetMethodBody().GetILAsByteArray())) == hash;
            }).ToArray();
        Require(matches.Length == 1, "Unexpected method version: " + type.Name + "." + name);
        return matches[0];
    }
    static bool IsMember(CodeInstruction instruction, string type, string member)
    {
        var info = instruction.operand as MemberInfo;
        return info != null && info.DeclaringType != null && info.DeclaringType.Name == type && info.Name == member;
    }
    static bool IsBranchTo(CodeInstruction instruction, CodeInstruction target)
    {
        return instruction.operand is Label && target.labels.Contains((Label)instruction.operand);
    }
    static bool IsInt9(CodeInstruction instruction)
    {
        return (instruction.opcode == OpCodes.Ldc_I4_S || instruction.opcode == OpCodes.Ldc_I4) && Convert.ToInt32(instruction.operand) == 9;
    }

    // Preserve the original clear/init and the original RemoveWhaleActiveTimerAction.
    // Only skip the destructive middle (including tile generation/deposit creation).
    static IEnumerable<CodeInstruction> ProtectArea(IEnumerable<CodeInstruction> original, ILGenerator generator)
    {
        var il = original.ToList();
        Require(il.Count == 850, "Unexpected DestroyArea instruction count.");
        Require(il[38].opcode == OpCodes.Stloc_3 && il[39].opcode == OpCodes.Ldarg_2 && il[39].blocks.Count == 0,
            "Unexpected DestroyArea initialization.");
        Require(IsMember(il[833], "GenerateNewTilesTimerAction", ".ctor") && IsMember(il[835], "GameManager", "get_GameLoop") &&
            IsMember(il[847], "RemoveWhaleActiveTimerAction", ".ctor") && il[835].blocks.Count == 0,
            "Unexpected DestroyArea cleanup.");
        // Both positions are outside all original exception regions; stacks are empty.
        Label complete = generator.DefineLabel();
        il[835].labels.Add(complete);
        var skip = new CodeInstruction(OpCodes.Br, complete);
        skip.labels.AddRange(il[39].labels);
        il[39].labels.Clear();
        il.Insert(39, skip);
        return il;
    }

    // Redirect the rare whole-planet destruction case to the harmless area path,
    // and skip the subsequent planet-removal step. Other whale behavior is unchanged.
    static IEnumerable<CodeInstruction> ProtectWholePlanet(IEnumerable<CodeInstruction> original)
    {
        var il = original.ToList();
        Require(il.Count == 1596, "Unexpected whale Update instruction count.");
        Require(IsMember(il[1314], "SpaceWhaleComponent", "spaceWhaleAttackType") && IsInt9(il[1315]) &&
            IsBranchTo(il[1316], il[1323]) && IsMember(il[1321], "PlanetComponent", "DestroyWholePlanet") &&
            IsMember(il[1328], "PlanetComponent", "DestroyArea"), "Unexpected whole-planet attack branch.");
        Require(IsMember(il[1542], "SpaceWhaleComponent", "spaceWhaleAttackType") && IsInt9(il[1543]) &&
            IsBranchTo(il[1544], il[1560]) && IsMember(il[1559], "PlanetComponent", "FinishDestroyingWholePlanet"),
            "Unexpected whole-planet cleanup branch.");
        // Same stack behavior and instruction count as the original comparisons.
        // The serialized, valid attack types are 0..9; -1 is not an attack type.
        foreach (int i in new[]{1315,1543}) { il[i].opcode = OpCodes.Ldc_I4_M1; il[i].operand = null; }
        return il;
    }
}

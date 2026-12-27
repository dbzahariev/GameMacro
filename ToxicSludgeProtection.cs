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

[BepInPlugin("gamemacro.bwl.toxicsludgeprotection", "GameMacro Toxic Sludge Protection", "0.1.0")]
public sealed class ToxicSludgeProtection : BaseUnityPlugin
{
    const string Id = "gamemacro.bwl.toxicsludgeprotection";
    const string AssemblyHash = "f4582a8c9b93df4465640677ed6a8b23a5fb38418e5f70996df75e31c890cb7e";
    const string MethodHash = "d6c9507b209e829570304e3b309dab7d15e5980139e84304c3e3bbe8f0ed6c97";
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro");
    static readonly string Flag = Path.Combine(Folder, "bwl-toxic-sludge-protection.enabled");
    static readonly string State = Path.Combine(Folder, "bwl-toxic-sludge-protection.status");
    static string lastState;
    Harmony harmony;

    void Awake()
    {
        try
        {
            if (!File.Exists(Flag)) { Publish("disabled"); Logger.LogInfo("Toxic Sludge: vanilla (protection disabled)."); return; }
            var game = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "Assembly-CSharp");
            using (var stream = File.OpenRead(game.Location))
            using (var sha = SHA256.Create())
                Require(HashText(sha.ComputeHash(stream)) == AssemblyHash, "Unsupported game assembly; protection NOT applied.");
            var system = game.GetType("PollutionSystem", true);
            var method = system.GetMethod("TrySpawnToxicTile", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            Require(method != null && method.ReturnType == typeof(void) && method.GetParameters().Length == 0, "Unexpected spawn signature.");
            using (var sha = SHA256.Create())
                Require(HashText(sha.ComputeHash(method.GetMethodBody().GetILAsByteArray())) == MethodHash, "Unexpected spawn method IL.");
            harmony = new Harmony(Id);
            harmony.Patch(method, transpiler: new HarmonyMethod(typeof(ToxicSludgeProtection).GetMethod("Protect", BindingFlags.NonPublic | BindingFlags.Static)));
            Publish("waiting");
            Logger.LogInfo("Toxic Sludge Protection 0.1.0 loaded. Natural spawning is blocked only after Decontamination research. Restart to toggle.");
        }
        catch (Exception ex)
        {
            if (harmony != null) { try { harmony.UnpatchSelf(); } catch (Exception rollback) { Logger.LogError(rollback); } }
            Publish("error");
            Logger.LogError("Toxic Sludge Protection FAILED; " + ex);
        }
    }

    static void Publish(string status)
    {
        if (lastState == status) return;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(State, Process.GetCurrentProcess().Id + "|" + status);
            lastState = status;
        }
        catch (IOException) {} catch (UnauthorizedAccessException) {}
    }
    static bool ReportDecision(bool researched)
    {
        Publish(researched ? "enabled" : "waiting");
        return researched;
    }
    static string HashText(byte[] hash) { return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant(); }
    static void Require(bool good, string message) { if (!good) throw new InvalidOperationException(message); }
    static bool IsMember(CodeInstruction instruction, string type, string member)
    {
        var info = instruction.operand as MemberInfo;
        return info != null && info.DeclaringType != null && info.DeclaringType.Name == type && info.Name == member;
    }
    static bool IsBranchTo(CodeInstruction instruction, CodeInstruction target)
    {
        return instruction.operand is Label && target.labels.Contains((Label)instruction.operand);
    }

    // Preserve the game's candidate-list Clear, player/tutorial/technology checks,
    // and both existing timers. Inject only after vanilla spawn eligibility.
    // If Decontamination has been researched, take the existing no-spawn path.
    // Otherwise execute the original method, including first discovery.
    static IEnumerable<CodeInstruction> Protect(IEnumerable<CodeInstruction> original, ILGenerator generator)
    {
        var il = original.ToList();
        Require(il.Count == 337, "Unexpected TrySpawnToxicTile instruction count.");
        Require(IsMember(il[0], "PollutionSystem", "toxicTileCandidates") &&
            IsMember(il[16], "PlayerView", "get_Player") &&
            il[17].opcode == OpCodes.Ldstr && Equals(il[17].operand, "Steel") &&
            IsMember(il[18], "Player", "HasResearchedTechnology") &&
            (il[19].opcode == OpCodes.Brtrue_S || il[19].opcode == OpCodes.Brtrue) && IsBranchTo(il[19], il[25]) &&
            il[22].opcode == OpCodes.Ldstr && Equals(il[22].operand, "SpaceElevator") &&
            IsMember(il[23], "Player", "HasResearchedTechnology") &&
            IsMember(il[25], "GameManager", "EntityManager") &&
            il[25].blocks.Count == 0 && il[331].blocks.Count == 0,
            "Unexpected spawn eligibility branch.");
        Require(IsMember(il[331], "GameManager", "get_GameLoop") &&
            IsMember(il[332], "GameLoop", "get_GameTime") &&
            IsMember(il[333], "GameConstants", "ToxicTileTimeBetweenChecks") &&
            IsMember(il[335], "GameManager", "ToxicTileTimer") &&
            il[336].opcode == OpCodes.Ret, "Unexpected no-spawn timer path.");
        // IL_0058 and IL_03c5 are outside exception handlers with empty stacks.
        // Transfer incoming labels to the new guard, so BOTH original paths enter it.
        Label noSpawn = generator.DefineLabel();
        il[331].labels.Add(noSpawn);
        var loadView = new CodeInstruction(OpCodes.Ldloc_0);
        loadView.labels.AddRange(il[25].labels);
        il[25].labels.Clear();
        il.InsertRange(25, new[]{
            loadView,
            new CodeInstruction(OpCodes.Callvirt, il[16].operand),
            new CodeInstruction(OpCodes.Ldstr, "Decontamination"),
            new CodeInstruction(OpCodes.Callvirt, il[18].operand),
            new CodeInstruction(OpCodes.Call, typeof(ToxicSludgeProtection).GetMethod("ReportDecision", BindingFlags.NonPublic | BindingFlags.Static)),
            new CodeInstruction(OpCodes.Brtrue, noSpawn)
        });
        return il;
    }
}

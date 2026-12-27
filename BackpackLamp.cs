using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

// Local, singleplayer-only light. No inventory or network state is changed.
internal static class BackpackLamp
{
    static readonly string Flag = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro", "backpack-lamp.enabled");
    static readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "Lamba", "Cam Fener", "Bakir Fener", "Gaz Lambasi", "Kristal Lamba", "Yakut Fener", "Kehribar Lamba", "Yildiz Tasi Lambasi", "Kobalt Mavisi Fener", "Volkan Cami Fener", "Kehribar Fener",
        "Lamp", "Glass Lantern", "Copper Lantern", "Oil Lamp", "Crystal Lamp", "Ruby Lantern", "Amber Lamp", "Starstone Lamp", "Cobalt Blue Lantern", "Volcanic Glass Lantern", "Amber Lantern"
    };
    static MethodInfo ready, host, local, all, inventory, count, database, lampState, lampItem;
    static FieldInfo headlamp, items, displayName, baseItem;
    static Behaviour controlled;
    static bool oldEnabled, initialized, reported;
    static float next;
    static object cachedDb;
    static readonly List<object> candidates = new List<object>();

    static Type T(string name) { return AccessTools.TypeByName("DigDeliver." + name); }
    static void Init()
    {
        Type avatar = T("PlayerAvatar"), inv = T("PlayerInventory"), db = T("GameDatabase"), item = T("ItemDefinition"), lamps = T("LampState"), saver = T("GameSaver");
        ready = AccessTools.PropertyGetter(saver, "WorldReady");
        host = AccessTools.PropertyGetter(saver, "IsHost");
        local = AccessTools.PropertyGetter(avatar, "Local");
        all = AccessTools.PropertyGetter(avatar, "All");
        inventory = AccessTools.PropertyGetter(avatar, "Inventory");
        count = AccessTools.Method(inv, "Count", new[] { item });
        database = AccessTools.PropertyGetter(db, "Instance");
        lampState = AccessTools.PropertyGetter(lamps, "Instance");
        lampItem = AccessTools.PropertyGetter(lamps, "LampItem");
        headlamp = AccessTools.Field(avatar, "headlamp");
        items = AccessTools.Field(db, "items");
        displayName = AccessTools.Field(item, "displayName");
        baseItem = AccessTools.Field(item, "baseItem");
        foreach (MethodInfo m in new[] { ready, host, local, all, inventory, count, database, lampState, lampItem })
            if (m == null) throw new MissingMethodException("Backpack lamp API unavailable");
        foreach (FieldInfo f in new[] { headlamp, items, displayName, baseItem })
            if (f == null) throw new MissingFieldException("Backpack lamp API unavailable");
        initialized = true;
    }
    static bool IsLamp(object item)
    {
        for (int i = 0; i < 8 && item != null; i++)
        {
            UnityEngine.Object obj = item as UnityEngine.Object;
            if (obj == null) return false;
            string n = displayName.GetValue(item) as string;
            if (n != null)
            {
                int slash = n.LastIndexOf('/');
                if (Names.Contains(n.Substring(slash + 1).Trim())) return true;
            }
            item = baseItem.GetValue(item);
        }
        return false;
    }
    static bool HasLamp(object inv, ManualLogSource log)
    {
        object state = lampState.Invoke(null, null);
        if (state as UnityEngine.Object != null)
        {
            object native = lampItem.Invoke(state, null);
            if (native as UnityEngine.Object != null && (int)count.Invoke(inv, new[] { native }) > 0) return true;
        }
        object db = database.Invoke(null, null);
        if (db as UnityEngine.Object == null) return false;
        if (!ReferenceEquals(db, cachedDb))
        {
            candidates.Clear();
            IEnumerable list = items.GetValue(db) as IEnumerable;
            if (list != null) foreach (object item in list) if (IsLamp(item)) candidates.Add(item);
            cachedDb = db;
            log.LogInfo("Backpack lamp: recognized " + candidates.Count + " item definitions.");
        }
        foreach (object item in candidates) if (item as UnityEngine.Object != null && (int)count.Invoke(inv, new[] { item }) > 0) return true;
        return false;
    }
    internal static void Release()
    {
        if (controlled != null) controlled.enabled = oldEnabled;
        controlled = null;
    }
    internal static void Tick(ManualLogSource log)
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.25f;
        try
        {
            if (!File.Exists(Flag)) { Release(); return; }
            if (!initialized) Init();
            if (!(bool)ready.Invoke(null, null) || !(bool)host.Invoke(null, null)) { Release(); return; }
            ICollection connected = all.Invoke(null, null) as ICollection;
            Component player = local.Invoke(null, null) as Component;
            if (connected == null || connected.Count != 1 || player == null) { Release(); return; }
            Component inv = inventory.Invoke(player, null) as Component;
            Behaviour light = headlamp.GetValue(player) as Behaviour;
            if (inv == null || light == null || !HasLamp(inv, log)) { Release(); return; }
            if (controlled != light)
            {
                Release();
                controlled = light;
                oldEnabled = light.enabled;
                log.LogInfo("Backpack lamp: native headlamp enabled.");
            }
            light.enabled = true;
        }
        catch (Exception ex)
        {
            Release();
            if (!reported) { reported = true; log.LogWarning("Backpack lamp: " + ex); }
            next = Time.unscaledTime + 2f;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using System.Text;
using I2.Loc;
using UnityEngine;
using System.Runtime.CompilerServices;

// Plain managed helper: no additional Unity component is registered at startup.
internal static class BulgarianLocalization
{
    static readonly string Choice = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro", "bulgarian-menu-choice.txt");
    static string lastCode;
    static PropertyInfo codeProperty;
    static float nextAttempt = -1f;
    static int attempts;
    static bool finished;
    static Array menuLanguages;
    static FieldInfo menuLanguagesField;
    static MethodInfo menuLanguagesGetter;
    static Harmony menuHarmony;
    static BepInEx.Logging.ManualLogSource menuLogger;
    static FieldInfo contentField;
    static MethodInfo rectFactory, sizeFactory, layoutFactory, buttonFactory, themeGetter;
    static Type textType;

    // Copy visual settings only: keep the original factory button's Bulgarian callback.
    static void CopyLabelStyle(Component source, Component target)
    {
        if (source == null || target == null) return;
        foreach (string name in new[] { "font", "fontSharedMaterial", "fontSize", "fontSizeMin", "fontSizeMax",
            "enableAutoSizing", "alignment", "fontStyle", "fontWeight", "characterSpacing", "wordSpacing",
            "lineSpacing", "margin" })
        {
            var prop = AccessTools.Property(textType, name);
            if (prop == null || !prop.CanRead || !prop.CanWrite) continue;
            try { prop.SetValue(target, prop.GetValue(source, null), null); }
            catch (Exception ex) { Trace("Label style " + name + ": " + ex.Message); }
        }
        var style = AccessTools.Property(textType, "fontStyle");
        if (style != null && style.CanWrite)
            style.SetValue(target, Enum.ToObject(style.PropertyType, Convert.ToInt32(style.GetValue(target, null)) | 1), null);
        var weight = AccessTools.Property(textType, "fontWeight");
        if (weight != null && weight.CanWrite && weight.PropertyType.IsEnum)
            weight.SetValue(target, Enum.ToObject(weight.PropertyType, 700), null);
        Trace("Bulgarian label style copied from " + source.name);
    }

    static Component FindLanguageLabel(Transform content, string value)
    {
        var prop = AccessTools.Property(textType, "text");
        foreach (Component label in content.GetComponentsInChildren(textType, true))
            if (label.gameObject.activeInHierarchy && (string)prop.GetValue(label, null) == value) return label;
        return null;
    }

    const string DiagnosticVersion = "BG-DIAG-06";
    static int sequence;
    static void Trace(string message)
    {
        if (menuLogger != null) menuLogger.LogInfo("[" + DiagnosticVersion + " #" + (++sequence) + "] " + message);
    }
    static void TraceBuildStart(object __instance)
    {
        Trace("BuildLanguage ENTER; instance=" + __instance.GetType().FullName + "; list count=" + (menuLanguages == null ? -1 : menuLanguages.Length));
    }
    static void TraceBuildEnd(object __instance)
    {
        Trace("BuildLanguage EXIT");
        TraceContent(__instance);
    }
    static void TraceContent(object instance)
    {
        try
        {
            var content = contentField == null ? null : contentField.GetValue(instance) as Transform;
            if (content == null) { Trace("Content is null or not Transform"); return; }
            Trace("Content=" + content.name + "; children=" + content.childCount + "; active=" + content.gameObject.activeInHierarchy);
            if (textType == null) { Trace("TMP_Text type missing"); return; }
            var prop = AccessTools.Property(textType, "text");
            foreach (Component label in content.GetComponentsInChildren(textType, true))
                Trace("Label=" + prop.GetValue(label, null) + "; active=" + label.gameObject.activeInHierarchy + "; object=" + label.name);
        }
        catch (Exception ex) { Trace("Content inspection failed: " + ex); }
    }
    static void TraceTabStart(object __0)
    {
        Trace("ShowTab ENTER; argument=" + __0 + "; type=" + (__0 == null ? "null" : __0.GetType().FullName));
    }

    static void EnsureBulgarianButton(object __instance, object __0)
    {
        try
        {
            // Language is tab 3 in SettingsPanel.ShowTab.
            Trace("ShowTab EXIT; argument=" + __0);
            if (Convert.ToInt32(__0) != 3) { Trace("Skipping fallback: tab is not 3"); return; }
            TraceContent(__instance);
            var content = contentField.GetValue(__instance) as Transform;
            if (content == null) { Trace("Fallback stopped: content missing"); return; }
            var template = FindLanguageLabel(content, "Română") ?? FindLanguageLabel(content, "Svenska") ?? FindLanguageLabel(content, "English");
            foreach (Transform row in content)
            {
                if (!row.gameObject.activeSelf) continue;
                foreach (Component label in row.GetComponentsInChildren(textType, true))
                    if ((string)AccessTools.Property(textType, "text").GetValue(label, null) == "Български")
                    {
                        CopyLabelStyle(template, label);
                        ApplyBulgarianButtonFont(label);
                        menuLogger.LogInfo("Bulgarian: existing language button found.");
                        return;
                    }
            }
            Trace("No existing Bulgarian button; creating row");
            var newRow = (Component)rectFactory.Invoke(null, new object[] { content, "Languages" });
            Trace("Row created: " + newRow.name);
            sizeFactory.Invoke(null, new object[] { newRow, -1f, 60f, -1f });
            Trace("Row size applied");
            var alignment = Enum.ToObject(layoutFactory.GetParameters()[3].ParameterType, 3);
            var layout = layoutFactory.Invoke(null, new object[] { newRow.gameObject, 12f, new RectOffset(0,0,0,0), alignment });
            AccessTools.Property(layout.GetType(), "childForceExpandWidth").SetValue(layout, true, null);
            Trace("Row layout applied");
            var theme = themeGetter.Invoke(null, null);
            bool selected = LocalizationManager.CurrentLanguageCode == "bg";
            var color = AccessTools.Field(theme.GetType(), selected ? "accentColor" : "panelInnerColor").GetValue(theme);
            Action click = delegate { codeProperty.SetValue(null, "bg", null); };
            Trace("Theme and color resolved; creating button");
            var button = (Component)buttonFactory.Invoke(null, new object[] { newRow.transform, "", click, color, 24f });
            Trace("Button created: " + button.name);
            var text = button.GetComponentInChildren(textType, true);
            CopyLabelStyle(template, text);
            AccessTools.Property(textType, "text").SetValue(text, "Български", null);
            var style = AccessTools.Property(textType, "fontStyle");
            if (style != null && style.CanWrite) style.SetValue(text, Enum.ToObject(style.PropertyType, Convert.ToInt32(style.GetValue(text, null)) | 1), null);
            if (selected) AccessTools.Property(textType, "color").SetValue(text, Color.white, null);
            ApplyBulgarianButtonFont(text);
            Trace("Fallback button label applied");
            TraceContent(__instance);
        }
        catch (Exception ex) { menuLogger.LogWarning("Bulgarian: fallback button failed: " + ex); }
    }


    public static T GetMenuLanguages<T>()
    {
        return (T)(object)menuLanguages;
    }

    static IEnumerable<CodeInstruction> ReplaceLanguageReads(IEnumerable<CodeInstruction> instructions)
    {
        int replacements = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ldsfld && Equals(instruction.operand, menuLanguagesField))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = menuLanguagesGetter;
                replacements++;
            }
            yield return instruction;
        }
        Trace("Transpiler replaced language reads: " + replacements);
        if (replacements == 0) throw new InvalidOperationException("No DIG language list reads found.");
    }

    static void PatchLanguageMenu(Type loc, FieldInfo field, Array languages)
    {
        Trace("PatchLanguageMenu start; languages=" + languages.Length);
        menuLanguages = languages;
        menuLanguagesField = field;
        menuLanguagesGetter = AccessTools.Method(typeof(BulgarianLocalization), "GetMenuLanguages").MakeGenericMethod(field.FieldType);
        var panel = AccessTools.TypeByName("DigDeliver.SettingsPanel");
        var build = AccessTools.Method(panel, "BuildLanguage", Type.EmptyTypes);
        var index = AccessTools.PropertyGetter(loc, "LanguageIndex");
        if (build == null || index == null) throw new MissingMethodException("DIG language menu methods");
        menuHarmony = new Harmony("gamemacro.dig.bulgarian.menu");
        var patch = new HarmonyMethod(typeof(BulgarianLocalization), "ReplaceLanguageReads");
        try
        {
            Trace("Patching BuildLanguage: " + build);
            menuHarmony.Patch(build, prefix: new HarmonyMethod(typeof(BulgarianLocalization), "TraceBuildStart"), postfix: new HarmonyMethod(typeof(BulgarianLocalization), "TraceBuildEnd"), transpiler: patch);
            Trace("BuildLanguage patch returned");
            menuHarmony.Patch(index, transpiler: patch);
            Trace("LanguageIndex patch returned");
            var factory = AccessTools.TypeByName("DigDeliver.UIFactory");
            contentField = AccessTools.Field(panel, "_content");
            rectFactory = AccessTools.Method(factory, "Rect");
            sizeFactory = AccessTools.Method(factory, "Size");
            layoutFactory = AccessTools.Method(factory, "HLayout");
            buttonFactory = AccessTools.Method(factory, "Button");
            themeGetter = AccessTools.PropertyGetter(panel, "Theme");
            textType = AccessTools.TypeByName("TMPro.TMP_Text");
            Trace("UI bindings: content=" + contentField + "; rect=" + rectFactory + "; size=" + sizeFactory + "; layout=" + layoutFactory + "; button=" + buttonFactory + "; theme=" + themeGetter + "; text=" + textType);
            var tab = AccessTools.Method(panel, "ShowTab");
            Trace("Patching ShowTab: " + tab);
            menuHarmony.Patch(tab, prefix: new HarmonyMethod(typeof(BulgarianLocalization), "TraceTabStart"), postfix: new HarmonyMethod(typeof(BulgarianLocalization), "EnsureBulgarianButton"));
            Trace("ShowTab patch returned");
        }
        catch { menuHarmony.UnpatchSelf(); throw; }
    }

    internal static void Tick(BepInEx.Logging.ManualLogSource logger)
    {
        menuLogger = logger;
        if (finished) { RememberChoice(); RefreshCyrillicWeight(); return; }
        float now = Time.unscaledTime;
        if (nextAttempt < 0f) { Trace("First tick; assembly=" + typeof(BulgarianLocalization).Assembly.Location + "; waiting for first safe update"); nextAttempt = now + 0.25f; return; }
        if (now < nextAttempt) return;
        nextAttempt = now + 0.25f;

        try
        {
            Trace("Registration attempt " + (attempts + 1));
            if (TryApply(logger)) { finished = true; Trace("Registration completed"); }
            else if (++attempts >= 480)
            {
                finished = true;
                logger.LogWarning("Bulgarian: no language source found.");
            }
        }
        catch (Exception error) { finished = true; logger.LogError(error); }
    }

    static void RememberChoice()
    {
        if (codeProperty == null) return;
        try
        {
            string current = LocalizationManager.CurrentLanguageCode;
            if (string.IsNullOrEmpty(current) || current == lastCode) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Choice));
            File.WriteAllText(Choice, current);
            lastCode = current;
        }
        catch (Exception) { }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool TryApply(BepInEx.Logging.ManualLogSource logger)
    {
        Trace("I2 sources=" + (LocalizationManager.Sources == null ? -1 : LocalizationManager.Sources.Count));
        if (LocalizationManager.Sources == null || LocalizationManager.Sources.Count == 0) return false;
        bool ready = false;
        foreach (var source in LocalizationManager.Sources)
            if (source != null && source.mTerms != null && source.mTerms.Count > 0 && source.GetLanguageIndexFromCode("en", true, false) >= 0) ready = true;
        if (!ready) return false;
        return Apply(logger);
    }

    // Build a Cyrillic-only TMP fallback from a user-provided Nunito ExtraBold TTF.
    // Never modify the game's font materials or distribute a font file.
    static UnityEngine.Object cyrillicAsset;
    static Font cyrillicSource;
    static bool fontAttempted;
    static float nextFontCheck;
    sealed class OriginalLabelFont
    {
        public UnityEngine.Object Font;
        public object Material;
    }
    static readonly Dictionary<Component, OriginalLabelFont> originalLabelFonts = new Dictionary<Component, OriginalLabelFont>();
    const string Cyrillic = "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЬЮЯабвгдежзийклмнопрстуфхцчшщъьюяЍѝ";

    static UnityEngine.Object GetCyrillicAsset()
    {
        if (fontAttempted) return cyrillicAsset;
        fontAttempted = true;
        var type = AccessTools.TypeByName("TMPro.TMP_FontAsset");
        if (type == null) return null;
        var path = Path.Combine(Path.GetDirectoryName(typeof(BulgarianLocalization).Assembly.Location), "Nunito-ExtraBold.ttf");
        Trace("Nunito file: " + path + "; exists=" + File.Exists(path));
        if (!File.Exists(path)) return null;
        UnityEngine.Object asset = null;
        Font font = null;
        try
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (method.Name == "CreateFontAsset") Trace("TMP API: " + method);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                if (method.Name == "TryAddCharacters") Trace("TMP API: " + method);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                var ps = method.GetParameters();
                if (method.Name != "CreateFontAsset" || ps.Length != 7 || ps[0].ParameterType != typeof(string) || ps[1].ParameterType != typeof(int) || !ps[4].ParameterType.IsEnum) continue;
                try
                {
                    var mode = Enum.Parse(ps[4].ParameterType, "SDFAA");
                    asset = method.Invoke(null, new object[] { path, 0, 64, 8, mode, 1024, 1024 }) as UnityEngine.Object;
                    Trace("Nunito direct path asset: " + (asset == null ? "null" : asset.name));
                    if (asset != null) break;
                }
                catch (Exception ex) { Trace("Nunito direct path failed: " + ex); }
            }
            if (asset == null)
            {
                font = new Font(path);
                var create = AccessTools.Method(type, "CreateFontAsset", new[] { typeof(Font) });
                if (create != null) asset = create.Invoke(null, new object[] { font }) as UnityEngine.Object;
                Trace("Nunito Font(path) asset: " + (asset == null ? "null" : asset.name));
            }
            if (asset == null) return null;
            var face = AccessTools.Property(type, "faceInfo");
            if (face != null) Trace("Nunito face: " + face.GetValue(asset, null));
            var add = AccessTools.Method(type, "TryAddCharacters", new[] { typeof(string), typeof(string).MakeByRefType(), typeof(bool) });
            bool ok = false;
            if (add != null)
            {
                object[] args = { Cyrillic, null, false };
                ok = (bool)add.Invoke(asset, args);
                Trace("Nunito alphabet check: " + ok + "; missing=" + args[1]);
            }
            else
            {
                add = AccessTools.Method(type, "TryAddCharacters", new[] { typeof(string), typeof(bool) });
                if (add != null) ok = (bool)add.Invoke(asset, new object[] { Cyrillic, false });
                Trace("Nunito alphabet check (alternate API): " + ok);
            }
            if (!ok) return null;
            // Populate Latin, numbers and punctuation as well, so mixed labels use one face.
            var extra = new StringBuilder();
            for (int c = 32; c <= 126; c++) extra.Append((char)c);
            extra.Append("«»„“”‘’–—…·•°×←→↑↓№éèáàöüñçÉÓăâîșț");
            var addExtra = AccessTools.Method(type, "TryAddCharacters", new[] { typeof(string), typeof(string).MakeByRefType(), typeof(bool) });
            if (addExtra != null)
            {
                object[] extraArgs = { extra.ToString(), null, false };
                addExtra.Invoke(asset, extraArgs);
                Trace("Nunito extra characters missing=" + extraArgs[1]);
            }
            else
            {
                addExtra = AccessTools.Method(type, "TryAddCharacters", new[] { typeof(string), typeof(bool) });
                if (addExtra != null) addExtra.Invoke(asset, new object[] { extra.ToString(), false });
            }
            var population = AccessTools.Property(type, "atlasPopulationMode");
            if (population == null || !population.CanWrite) return null;
            population.SetValue(asset, Enum.Parse(population.PropertyType, "Static"), null);
            asset.name = "GameMacro Nunito ExtraBold Cyrillic";
            asset.hideFlags = HideFlags.HideAndDontSave;
            cyrillicSource = font;
            cyrillicAsset = asset;
            Trace("Nunito ExtraBold ready; Bulgarian alphabet verified; atlas frozen.");
            return asset;
        }
        catch (Exception ex) { Trace("Nunito setup failed: " + ex); return null; }
        finally
        {
            if (asset != null && asset != cyrillicAsset) UnityEngine.Object.Destroy(asset);
            if (font != null && font != cyrillicSource) UnityEngine.Object.Destroy(font);
            if (cyrillicAsset == null) Trace("Nunito unavailable; keeping original fallback.");
        }
    }

    static void RefreshVisibleText()
    {
        if (textType == null) return;
        var dirty = AccessTools.Method(textType, "SetAllDirty", Type.EmptyTypes);
        if (dirty == null) return;
        foreach (var obj in Resources.FindObjectsOfTypeAll(textType))
        {
            var label = obj as Component;
            if (label != null && label.gameObject.activeInHierarchy) dirty.Invoke(label, null);
        }
    }

    static void ApplyBulgarianButtonFont(Component label)
    {
        try
        {
            var asset = GetCyrillicAsset();
            if (asset == null || label == null) return;
            AccessTools.Property(textType, "font").SetValue(label, asset, null);
            var material = AccessTools.Property(asset.GetType(), "material").GetValue(asset, null);
            AccessTools.Property(textType, "fontSharedMaterial").SetValue(label, material, null);
            var style = AccessTools.Property(textType, "fontStyle");
            style.SetValue(label, Enum.ToObject(style.PropertyType, Convert.ToInt32(style.GetValue(label, null)) | 1), null);
            Trace("Cyrillic font applied to Bulgarian language button.");
        }
        catch (Exception ex) { Trace("Optional Bulgarian button font failed: " + ex.Message); }
    }

    static bool ContainsCyrillic(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        foreach (char c in value) if (c >= '\u0400' && c <= '\u052f') return true;
        return false;
    }

    static Harmony fontHarmony;
    static bool applyingLabelFont;
    static bool fontHookErrorLogged;
    static PropertyInfo hookFont, hookMaterial, hookText;
    static object nunitoMaterial;

    // Apply after text assignment, never during mesh generation.
    static void AfterTextAssigned(object __instance)
    {
        if (applyingLabelFont || cyrillicAsset == null) return;
        var label = __instance as Component;
        if (label == null) return;
        applyingLabelFont = true;
        try
        {
            string value = hookText.GetValue(label, null) as string;
            bool useNunito = ContainsCyrillic(value) &&
                (LocalizationManager.CurrentLanguageCode == "bg" || value == "Български");
            var primary = hookFont.GetValue(label, null) as UnityEngine.Object;
            OriginalLabelFont original;
            if (useNunito)
            {
                if (primary == null || primary == cyrillicAsset) return;
                originalLabelFonts[label] = new OriginalLabelFont { Font = primary, Material = hookMaterial.GetValue(label, null) };
                hookFont.SetValue(label, cyrillicAsset, null);
                hookMaterial.SetValue(label, nunitoMaterial, null);
            }
            else if (originalLabelFonts.TryGetValue(label, out original))
            {
                if (primary == cyrillicAsset)
                {
                    hookFont.SetValue(label, original.Font, null);
                    hookMaterial.SetValue(label, original.Material, null);
                }
                originalLabelFonts.Remove(label);
            }
        }
        catch (Exception ex)
        {
            if (!fontHookErrorLogged) { fontHookErrorLogged = true; Trace("Nunito text assignment hook failed: " + ex); }
        }
        finally { applyingLabelFont = false; }
    }

    static void InstallFontAssignmentHooks()
    {
        try
        {
            var asset = GetCyrillicAsset();
            if (asset == null || textType == null) return;
            hookFont = AccessTools.Property(textType, "font");
            hookMaterial = AccessTools.Property(textType, "fontSharedMaterial");
            hookText = AccessTools.Property(textType, "text");
            if (hookFont == null || hookMaterial == null || hookText == null) return;
            nunitoMaterial = AccessTools.Property(asset.GetType(), "material").GetValue(asset, null);
            fontHarmony = new Harmony("gamemacro.dig.bulgarian.font.render");
            var setter = hookText.GetSetMethod(true);
            if (setter != null)
            {
                fontHarmony.Patch(setter, postfix: new HarmonyMethod(typeof(BulgarianLocalization), "AfterTextAssigned"));
                Trace("Nunito text assignment hook installed; no render hooks.");
            }
            else Trace("Nunito text setter unavailable; periodic recovery retained.");
        }
        catch (Exception ex) { Trace("Nunito text assignment hook setup failed: " + ex); }
    }

    // TMP fallback resolution may select the primary face for some Cyrillic glyphs.
    // Use a single face for mixed Cyrillic labels, retaining the original style flags.
    static void RefreshCyrillicWeight()
    {
        if (Time.unscaledTime < nextFontCheck) return;
        nextFontCheck = Time.unscaledTime + 0.1f;
        try
        {
            if (textType == null) return;
            var fontProperty = AccessTools.Property(textType, "font");
            var materialProperty = AccessTools.Property(textType, "fontSharedMaterial");
            var textProperty = AccessTools.Property(textType, "text");
            if (fontProperty == null || materialProperty == null || textProperty == null) return;
            bool bg = LocalizationManager.CurrentLanguageCode == "bg";
            var asset = cyrillicAsset;
            if (bg && asset == null) asset = GetCyrillicAsset();
            if (asset == null) return;
            var material = AccessTools.Property(asset.GetType(), "material").GetValue(asset, null);
            var dirty = AccessTools.Method(textType, "SetAllDirty", Type.EmptyTypes);
            var remove = new List<Component>();
            int changed = 0;
            foreach (var pair in originalLabelFonts)
            {
                var label = pair.Key;
                if (label == null) { remove.Add(label); continue; }
                string value = textProperty.GetValue(label, null) as string;
                if (ContainsCyrillic(value) && (bg || value == "Български")) continue;
                if (fontProperty.GetValue(label, null) as UnityEngine.Object == asset)
                {
                    fontProperty.SetValue(label, pair.Value.Font, null);
                    materialProperty.SetValue(label, pair.Value.Material, null);
                    if (dirty != null) dirty.Invoke(label, null);
                }
                remove.Add(label);
            }
            foreach (var label in remove) originalLabelFonts.Remove(label);
            if (!bg) return;
            foreach (var obj in Resources.FindObjectsOfTypeAll(textType))
            {
                var label = obj as Component;
                if (label == null || !label.gameObject.activeInHierarchy) continue;
                string value = textProperty.GetValue(label, null) as string;
                if (!ContainsCyrillic(value)) continue;
                var primary = fontProperty.GetValue(label, null) as UnityEngine.Object;
                if (primary == null || primary == asset) continue;
                originalLabelFonts[label] = new OriginalLabelFont { Font = primary, Material = materialProperty.GetValue(label, null) };
                fontProperty.SetValue(label, asset, null);
                materialProperty.SetValue(label, material, null);
                if (dirty != null) dirty.Invoke(label, null);
                changed++;
            }
            if (changed > 0) Trace("Nunito uniform Cyrillic labels=" + changed + "; original style flags retained");
        }
        catch (Exception ex) { Trace("Optional uniform Cyrillic font failed: " + ex); }
    }

    static void NotebookTitleFit(object __instance)
    {
        try
        {
            var title = AccessTools.Field(__instance.GetType(), "_title").GetValue(__instance) as Component;
            if (title == null) return;
            var min = AccessTools.Property(title.GetType(), "fontSizeMin");
            if (min != null) min.SetValue(title, LocalizationManager.CurrentLanguageCode == "bg" ? 18f : 26f, null);
        }
        catch (Exception ex) { Trace("Optional notebook title fit: " + ex.Message); }
    }

    static void InstallNotebookFit()
    {
        try
        {
            var panel = AccessTools.TypeByName("DigDeliver.TutorialNotebookPanel");
            var method = AccessTools.Method(panel, "Show", new[] { typeof(int) });
            if (method != null) menuHarmony.Patch(method, postfix: new HarmonyMethod(typeof(BulgarianLocalization), "NotebookTitleFit"));
        }
        catch (Exception ex) { Trace("Optional notebook title patch failed: " + ex.Message); }
    }

    static bool Apply(BepInEx.Logging.ManualLogSource logger)
    {
        var translations = new Dictionary<string, string>(StringComparer.Ordinal);
        string path = Path.Combine(Path.GetDirectoryName(typeof(BulgarianLocalization).Assembly.Location), "BulgarianTranslations.tsv");
        Trace("Reading dictionary: " + path);
        foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
        {
            int sep = line.IndexOf('\t');
            if (sep <= 0) continue;
            translations[line.Substring(0, sep)] = Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(sep + 1)));
        }
        Trace("Dictionary entries=" + translations.Count);
        int count = 0;
        foreach (var source in LocalizationManager.Sources)
        {
            int en = source.GetLanguageIndexFromCode("en", true, false);
            Trace("Source English index=" + en);
            if (en < 0) continue;
            source.LoadLanguage(en, false, false, false, false);
            int bg = source.GetLanguageIndexFromCode("bg", true, false);
            if (bg < 0)
            {
                source.AddLanguage("Bulgarian", "bg");
                bg = source.GetLanguageIndexFromCode("bg", true, false);
            }
            Trace("Source Bulgarian index=" + bg + "; terms=" + source.mTerms.Count);
            if (bg < 0) continue;
            source.mLanguages[bg].SetCanBeUnLoaded(false);
            foreach (var term in source.mTerms)
            {
                string value;
                if (translations.TryGetValue(term.Term, out value)) count++;
                else value = term.GetTranslation(en, null, false);
                term.SetTranslation(bg, value ?? "", null);
            }
        }
        Trace("Translated terms applied=" + count);
        if (count == 0) return false;
        var loc = AccessTools.TypeByName("DigDeliver.Loc");
        if (loc == null) throw new MissingMemberException("DigDeliver.Loc");
        var field = AccessTools.Field(loc, "Languages");
        codeProperty = AccessTools.Property(loc, "Code");
        if (field == null || codeProperty == null) throw new MissingMemberException("DIG language menu API");
        var list = (Array)field.GetValue(null);
        Trace("Original DIG language count=" + list.Length);
        var element = list.GetType().GetElementType();
        var code = AccessTools.Field(element, "code");
        bool exists = false;
        foreach (object language in list)
            if ((string)code.GetValue(language) == "bg") exists = true;
        Trace("Bulgarian already in DIG list=" + exists);
        if (!exists)
        {
            var ctor = AccessTools.Constructor(element, new[] { typeof(string), typeof(string), typeof(string) });
            if (ctor == null) throw new MissingMethodException("DIG language constructor");
            var extended = Array.CreateInstance(element, list.Length + 1);
            Array.Copy(list, extended, list.Length);
            extended.SetValue(ctor.Invoke(new object[] { "bg", "Bulgarian", "Български" }), list.Length);
            field.SetValue(null, extended);
            if (((Array)field.GetValue(null)).Length != extended.Length)
                throw new InvalidOperationException("DIG language list could not be extended");
        }
        PatchLanguageMenu(loc, field, (Array)field.GetValue(null));
        InstallNotebookFit();
        InstallFontAssignmentHooks();
        logger.LogInfo("Bulgarian: patched language menu and selection index; " + menuLanguages.Length + " languages.");
        if (File.Exists(Choice) && File.ReadAllText(Choice).Trim() == "bg")
            codeProperty.SetValue(null, "bg", null);
        RememberChoice();
        logger.LogInfo("Bulgarian: registered in DIG language menu; " + count + " translated terms.");
        return true;
    }
}

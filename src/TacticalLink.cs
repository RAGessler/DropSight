using System;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DropSight
{
    // Optional link to Tactical Map MFD: a DROP page beside the full-size map with the bombsight camera on it.
    // That mod has a public way to add pages, but in 1.2.0 it leaves them without a place, a background or a working
    // button, so this uses the one it makes its own pages with. Everything is found by name once, at the start.
    // If anything is missing there is no page, and nothing else changes.
    internal static class TacticalLink
    {
        internal const string Id = "com.nuclearoption.tacticalmapmfd";
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private static MethodInfo install, prepare, newLabel, newButton, style;
        private static FieldInfo ink; // its colour for titles, white will do without
        private static MFDScreen page;

        internal static bool PageOpen
        {
            get { return page != null && page.isActive && DynamicMap.mapMaximized && !GameplayUI.GameIsPaused; }
        }

        internal static void Start(Harmony harmony)
        {
            PluginInfo info;
            if (!Plugin.OnMfd.Value || !Chainloader.PluginInfos.TryGetValue(Id, out info) || info.Instance == null) return;
            try
            {
                Assembly code = info.Instance.GetType().Assembly;
                Type shell = Class(code, "UI.MfdMapShell"), ui = Class(code, "UI.MfdUi"), theme = Class(code, "UI.MfdTheme"), form = Class(code, "Api.MfdJsonFormRenderer");
                install = Method(shell, "InstallClonedPalaPanel", 6);
                prepare = Method(ui, "PrepareNativePanel", 3);
                newLabel = Method(ui, "NativeLabel", 7);
                style = Method(theme, "GetControl", 1);
                ink = theme.GetField("InkBright", Static);
                newButton = Method(form, "CreatePresetButton", 7);
                // Its pages come first and those of others last, each time it makes them.
                harmony.Patch(Method(shell, "InstallExternalPages", 1), postfix: new HarmonyMethod(typeof(TacticalLink).GetMethod("AfterPages", Static)));
                Plugin.Log.LogInfo("Linked with Tactical Map MFD " + info.Metadata.Version);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("No page on Tactical Map MFD " + info.Metadata.Version + ": " + ex.Message);
            }
        }

        private static Type Class(Assembly code, string name)
        {
            Type t = code.GetType("TacticalMapMFD." + name);
            if (t == null) throw new MissingMemberException(name + " not found");
            return t;
        }

        private static MethodInfo Method(Type type, string name, int arguments)
        {
            foreach (MethodInfo m in type.GetMethods(Static))
                if (m.Name == name && m.GetParameters().Length == arguments) return m;
            throw new MissingMemberException(type.Name + "." + name + " not found");
        }

        private static void AfterPages(VirtualMFD mfd)
        {
            try // it runs inside the other mod's code, which must not see our errors
            {
                install.Invoke(null, new object[] { mfd, Plugin.Id, "DROP", "TacticalMapMFD_DropSight", new Action<MFDScreen>(Build), "[Drop Sight]" });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("No page on Tactical Map MFD: " + ex);
            }
        }

        private static void Build(MFDScreen screen)
        {
            object[] made = { screen, null, null };
            if (!(bool)prepare.Invoke(null, made)) return;
            RectTransform panel = (RectTransform)made[1];
            Vector2 size = (Vector2)made[2];
            const float edge = 12f, title = 22f, high = 26f, gap = 8f;

            TextMeshProUGUI name = (TextMeshProUGUI)newLabel.Invoke(null, new object[] { panel, "DropTitle", "DROP SIGHT", 14f, FontStyles.Bold, TextAlignmentOptions.Center, ink != null ? ink.GetValue(null) : Color.white });
            Top(name.rectTransform, edge, -10f, size.x - 2f * edge, title);

            // As large as fits between the title and the button.
            float above = 10f + title + gap, below = edge + high + gap;
            float across = Mathf.Min(size.x - 2f * edge, size.y - above - below);
            SightView.BuildPage(panel, new Vector2(0f, (below - above) * 0.5f), across);

            object[] button = { panel, "Btn_DROP_width", "GROUND SHOWN", style.Invoke(null, new object[] { "map_toggle" }), true, null, null };
            Button wider = (Button)newButton.Invoke(null, button);
            Top((RectTransform)wider.transform, edge, high + edge - size.y, size.x - 2f * edge, high);
            wider.onClick.AddListener(Sight.NextWidth);
            page = screen;
        }

        private static void Top(RectTransform r, float x, float y, float wide, float high)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(wide, high);
        }
    }
}

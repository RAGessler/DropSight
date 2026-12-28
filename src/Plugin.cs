using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace DropSight
{
    public enum ViewPlace { Cockpit, Screen, Off }

    [BepInPlugin(Id, "Drop Sight", "0.3.3")]
    [BepInDependency(TacticalLink.Id, BepInDependency.DependencyFlags.SoftDependency)] // only so that it loads first
    public class Plugin : BaseUnityPlugin
    {
        public const string Id = "ragessler.dropsight";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> OnMap, OnMinimap, OnePress, Outside, LogDrops, OnMfd, OnCompass;
        internal static ConfigEntry<ViewPlace> View;
        internal static ConfigEntry<float> ViewWidth, ViewSize, ViewX, ViewY, SeatLeft, SeatDown, SeatSize;
        internal static ConfigEntry<int> ViewRate;
        internal static ConfigEntry<KeyCode> ViewKey;

        private void Awake()
        {
            Log = Logger;
            OnMinimap = Config.Bind("Map", "ShowOnMinimap", true, "Mark the landing point on the minimap.");
            OnMap = Config.Bind("Map", "ShowOnMap", true, "Mark the landing point on the full-size map, with the fall time.");
            View = Config.Bind("Camera", "Place", ViewPlace.Cockpit, "Where the bombsight camera is shown while cargo is selected in flight. Cockpit: down to your left, so you only see it when you look there. Screen: a panel at a fixed place on screen.");
            Outside = Config.Bind("Camera", "ShowInOutsideViews", false, "Also show the bombsight camera in outside views, as a panel on screen.");
            SeatLeft = Config.Bind("Camera", "CockpitLeft", 62f, new ConfigDescription("Cockpit: how many degrees to the left of the nose. Negative is to the right.", new AcceptableValueRange<float>(-150f, 150f)));
            SeatDown = Config.Bind("Camera", "CockpitDown", 29f, new ConfigDescription("Cockpit: how many degrees below the nose.", new AcceptableValueRange<float>(-30f, 65f)));
            SeatSize = Config.Bind("Camera", "CockpitSize", 22f, new ConfigDescription("Cockpit: size in degrees of your view.", new AcceptableValueRange<float>(8f, 60f)));
            ViewKey = Config.Bind("Camera", "Key", KeyCode.F11, "Moves the bombsight camera: cockpit, screen, off. With Shift it changes how much ground the camera shows.");
            ViewWidth = Config.Bind("Camera", "GroundShown", 2000f, new ConfigDescription("How many metres of ground the camera shows across. Very close to the ground it shows less.", new AcceptableValueRange<float>(100f, 10000f)));
            ViewSize = Config.Bind("Camera", "PanelSize", 300f, new ConfigDescription("Screen: size of the panel, on a screen 1080 high.", new AcceptableValueRange<float>(100f, 1000f)));
            ViewX = Config.Bind("Camera", "PanelX", 0.01f, new ConfigDescription("Screen: panel position, 0 = left edge, 1 = right edge.", new AcceptableValueRange<float>(0f, 1f)));
            ViewY = Config.Bind("Camera", "PanelY", 0.6f, new ConfigDescription("Screen: panel position, 0 = bottom, 1 = top.", new AcceptableValueRange<float>(0f, 1f)));
            ViewRate = Config.Bind("Camera", "MaxFramesPerSecond", 0, new ConfigDescription("Limits how often the camera picture is redrawn, to save performance. 0 = every frame, which is the smoothest.", new AcceptableValueRange<int>(0, 120)));
            OnMfd = Config.Bind("Camera", "TacticalMapMfdPage", true, "With Tactical Map MFD installed: add a DROP page with the bombsight camera to the panels beside the full-size map. Takes effect after a restart.");
            OnCompass = Config.Bind("Compass", "MarkDestroyedAirfields", true, "While a vehicle is selected to drop, mark your side's destroyed airfields on the HUD's compass, with the heading to fly.");
            OnePress = Config.Bind("Doors", "DropOnFirstPress", true, "In flight, pressing drop with the doors closed opens them and drops as soon as they are open. The marker allows for the time they need. Off: the first press only opens the doors, as in the unmodded game, and the marker shows a drop with open doors.");
            LogDrops = Config.Bind("Debug", "LogDrops", true, "After each drop, write how far it landed from the marker to BepInEx's log.");

            try
            {
                // Fails here, once, if a game update moved something this mod relies on.
                RuntimeHelpers.RunClassConstructor(typeof(Cargo).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(Doors).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(Airfields).TypeHandle);
                Harmony harmony = new Harmony(Id);
                harmony.PatchAll(typeof(DropPatch));
                harmony.PatchAll(typeof(FirePatch));
                TacticalLink.Start(harmony);
            }
            catch (Exception ex)
            {
                Logger.LogError("Not compatible with this game version, staying off: " + ex);
                return;
            }

            // Own hidden object, so a scene change cannot remove it.
            GameObject go = new GameObject("DropSight");
            go.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(go);
            go.AddComponent<Sight>();
            Logger.LogInfo("Drop Sight loaded");
        }

        internal static string Describe(Prediction p)
        {
            int s = Mathf.RoundToInt(p.FallTime + p.Delay);
            return p.Cargo.unitName + "\nFALL " + s / 60 + ":" + (s % 60).ToString("00") + (p.Water ? "  WATER" : "")
                + (p.DoorTime > 0f ? "\nDOORS " + p.DoorTime.ToString("F1") + " s" : "");
        }
    }

    // Every airdropped unit gets one of these as its parachutes are attached.
    [HarmonyPatch(typeof(CargoDeploymentSystem), "Initialize")]
    internal static class DropPatch
    {
        private static void Postfix(Unit attachedUnit)
        {
            try { DropLog.Dropped(attachedUnit); }
            catch (Exception ex) { Plugin.Log.LogError(ex); }
        }
    }

    internal class Sight : MonoBehaviour
    {
        private const float PredictEvery = 0.1f;
        private Aircraft plane;
        private Prediction prediction;
        private float nextPrediction;
        private bool markerFailed, viewFailed, compassFailed;

        // The landing point as drawn. Each new prediction moves it over smoothly rather than at once.
        internal static GlobalPosition Shown;

        private void Ease(bool fresh)
        {
            GlobalPosition target = prediction.Now;
            Shown = Shown + prediction.Drift * Time.deltaTime;
            Vector3 off = target - Shown;
            Shown = fresh || off.sqrMagnitude > 500f * 500f ? target : Shown + off * (1f - Mathf.Exp(-Time.deltaTime / 0.4f));
        }

        private void LateUpdate()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Aircraft now = hud != null ? hud.aircraft : null;
            if (now != plane)
            {
                plane = now;
                prediction = null;
                nextPrediction = 0f;
                DropLog.Forget();
                MapMarker.Remove();
                SightView.Remove();
                Airfields.Remove();
            }
            DropLog.Watch();
            Doors.Watch();

            try
            {
                UnitDefinition before = prediction != null ? prediction.Cargo : null;
                Predict();
                if (prediction != null) Ease(prediction.Cargo != before);
                if (!markerFailed) MapMarker.Draw(plane, prediction);
            }
            catch (Exception ex)
            {
                if (!markerFailed) Plugin.Log.LogError("Landing marker stopped: " + ex);
                markerFailed = true;
                prediction = null;
                MapMarker.Remove();
            }
            try
            {
                if (!compassFailed) Airfields.Draw(plane);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Airfields on the compass stopped: " + ex);
                compassFailed = true;
                Airfields.Remove();
            }
            if (viewFailed) return;
            try
            {
                if (TacticalLink.PageOpen) SightView.DrawPage(plane, prediction);
                else if (prediction != null && Plugin.View.Value != ViewPlace.Off && ViewAllowed())
                    SightView.Draw(plane, prediction, Plugin.View.Value == ViewPlace.Cockpit && CameraStateManager.cameraMode == CameraMode.cockpit);
                else SightView.Hide();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Bombsight camera stopped: " + ex);
                viewFailed = true;
                SightView.Remove();
            }
        }

        private void Predict()
        {
            // Below 5 m the game rolls cargo out on its wheels instead of dropping it.
            UnitCargo bay = plane != null && !plane.disabled && plane.radarAlt > 5f ? Cargo.Selected(plane) : null;
            if (bay == null)
            {
                prediction = null;
                return;
            }
            float time = Time.timeSinceLevelLoad;
            if (prediction != null && prediction.Cargo == bay.shownDefinition && time < nextPrediction) return;
            nextPrediction = time + PredictEvery;
            prediction = Cargo.Predict(plane, bay);
            if (prediction != null) DropLog.Predicted(prediction);
        }

        private static bool ViewAllowed()
        {
            CameraMode mode = CameraStateManager.cameraMode;
            return !DynamicMap.mapMaximized && !GameplayUI.GameIsPaused && !GameplayUI.UIHidden
                && (mode == CameraMode.cockpit || Plugin.Outside.Value && (mode == CameraMode.orbit || mode == CameraMode.chase));
        }

        private void OnGUI()
        {
            Event e = Event.current;
            if (prediction == null || e.type != EventType.KeyDown || e.keyCode != Plugin.ViewKey.Value || e.keyCode == KeyCode.None) return;
            if (!e.shift)
            {
                ViewPlace next = Plugin.View.Value == ViewPlace.Cockpit ? ViewPlace.Screen : Plugin.View.Value == ViewPlace.Screen ? ViewPlace.Off : ViewPlace.Cockpit;
                Plugin.View.Value = next;
                // In the cockpit place it is usually out of view, which would look the same as off.
                AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
                if (report != null) report.ReportText("Drop camera: " + (next == ViewPlace.Cockpit ? "in cockpit, look down and left" : next == ViewPlace.Screen ? "on screen" : "off"), 3f);
            }
            else
            {
                NextWidth();
            }
        }

        internal static void NextWidth()
        {
            float width = Plugin.ViewWidth.Value;
            Plugin.ViewWidth.Value = width < 1000f ? 1000f : width < 2000f ? 2000f : width < 4000f ? 4000f : width < 8000f ? 8000f : 1000f;
        }
    }

    // Compares each drop with what the marker showed when the button was pressed.
    internal static class DropLog
    {
        private class Drop
        {
            public Unit Unit;
            public string Name;
            public Prediction Expected;
            public float Released;
            public GlobalPosition Last;
            public string Trace; // containers only: how it fell, as their parachutes are not fully understood yet
            public float NextTrace;
        }

        private const float Remember = 5f;
        private static Prediction pressed; // what was shown when the button was pressed with closed doors
        private static readonly List<Prediction> recent = new List<Prediction>();
        private static readonly List<Drop> drops = new List<Drop>();

        internal static void Forget()
        {
            recent.Clear();
            pressed = null;
        }

        internal static void Pressed()
        {
            // Further presses while the doors open change nothing.
            if (pressed != null && Time.timeSinceLevelLoad - pressed.Made < pressed.Delay + 1f) return;
            pressed = recent.Count > 0 ? recent[recent.Count - 1] : null;
        }

        internal static void Predicted(Prediction p)
        {
            recent.RemoveAll(old => p.Made - old.Made > Remember || old.Made > p.Made);
            recent.Add(p);
        }

        internal static void Dropped(Unit unit)
        {
            Aircraft plane;
            if (!Plugin.LogDrops.Value || !GameManager.GetLocalAircraft(out plane) || plane == null) return;
            if ((unit.transform.position - plane.transform.position).magnitude > 100f) return; // somebody else's
            foreach (Drop known in drops) if (known.Unit == unit) return; // a container's second set of parachutes
            float now = Time.timeSinceLevelLoad;
            Prediction best = null;
            foreach (Prediction p in recent)
                if (p.Cargo == unit.definition && (best == null || Mathf.Abs(now - p.Delay - p.Made) < Mathf.Abs(now - best.Delay - best.Made))) best = p;
            if (pressed != null && pressed.Cargo == unit.definition && Mathf.Abs(now - pressed.Made - pressed.Delay) < 3f) best = pressed;
            pressed = null;
            if (best == null) return;
            Drop d = new Drop();
            d.Unit = unit;
            d.Name = unit.definition.unitName;
            d.Expected = best;
            d.Released = now;
            if (unit is Container) d.Trace = "";
            drops.Add(d);
        }

        internal static void Watch()
        {
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                Drop d = drops[i];
                float fall = Time.timeSinceLevelLoad - d.Released;
                bool gone = d.Unit == null || d.Unit.disabled;
                if (!gone) d.Last = d.Unit.transform.position.ToGlobalPosition();
                if (!gone && d.Trace != null && fall >= d.NextTrace && d.Unit.rb != null)
                {
                    d.NextTrace = fall + 3f;
                    d.Trace += " " + fall.ToString("F0") + "s:" + d.Last.y.ToString("F0") + "m," + (-d.Unit.rb.linearVelocity.y).ToString("F1") + "m/s,"
                        + d.Unit.GetComponentsInChildren<Parachute>().Length + "ch";
                }
                bool down = !gone && fall > 3f && d.Unit.radarAlt < 5f && d.Unit.rb != null && Mathf.Abs(d.Unit.rb.linearVelocity.y) < 0.5f;
                if (!gone && !down && fall >= 0f) continue;
                drops.RemoveAt(i);
                if (fall < 0f) continue; // another mission started
                Vector3 off = d.Last - d.Expected.Point;
                off.y = 0f;
                Plugin.Log.LogInfo(d.Name + (down ? " landed " : " was lost ") + off.magnitude.ToString("F0") + " m from the marker, after "
                    + fall.ToString("F0") + " s (expected " + d.Expected.FallTime.ToString("F0") + " s)"
                    + (d.Expected.DoorTime > 0f ? ", dropped with closed doors" : ""));
                if (!string.IsNullOrEmpty(d.Trace)) Plugin.Log.LogInfo(d.Name + " fall (time, height, sink rate, chutes):" + d.Trace);
            }
        }
    }
}

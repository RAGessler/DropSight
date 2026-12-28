using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DropSight
{
    // Marks your side's destroyed airfields on the HUD's compass while a vehicle is selected to drop.
    internal static class Airfields
    {
        private const float LookEvery = 0.5f;
        private const int Most = 6;

        // Private game fields. Static construction fails once, at startup, if an update renamed one.
        private static readonly FieldInfo flatTape = Find(typeof(FlightHud), "compass");
        private static readonly FieldInfo flatText = Find(typeof(Altitude), "absAlt");
        private static readonly FieldInfo solidText = Find(typeof(PhysicalAltitudeGauge), "absAltDisplay");
        private static readonly FieldInfo solidLine = Find(typeof(PhysicalAirbaseOverlay), "glideslopeLineRenderer");

        private class Sign
        {
            public TMP_Text Text;
            public Component Diamond; // an Image on the flat HUD, a MeshRenderer on the 3D one
        }

        private static readonly List<Airbase> wrecked = new List<Airbase>();
        private static readonly List<Spot> spots = new List<Spot>();
        private static readonly List<Sign> signs = new List<Sign>();
        private static GameObject root;
        private static TMP_Text style; // the altitude readout: font, size and colour come from here
        private static MeshRenderer line;
        private static Transform tape;
        private static float nextLook, nextBuild;

        private static FieldInfo Find(Type type, string name)
        {
            FieldInfo f = AccessTools.Field(type, name);
            if (f == null) throw new MissingFieldException(type.Name, name);
            return f;
        }

        internal static void Remove()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            signs.Clear();
            wrecked.Clear();
            nextLook = nextBuild = 0f;
        }

        // What the game's map greys out as "No Hangars". Fields that never had a hangar count once every building is down.
        // Ships cannot be repaired by vehicles.
        internal static bool Destroyed(Airbase field)
        {
            if (field == null || field.center == null || field.disabled || field.AttachedAirbase) return false;
            if (field.hangars != null && field.hangars.Count > 0) return !field.AnyHangarsAvailable();
            return field.buildings != null && field.buildings.Count > 0 && field.GetStatus() <= 0f;
        }

        private static void Look(Aircraft plane)
        {
            wrecked.Clear();
            if (!Plugin.OnCompass.Value || plane == null || plane.disabled || plane.NetworkHQ == null) return;
            UnitCargo bay = Cargo.Selected(plane);
            if (bay == null || bay.shownDefinition.unitPrefab == null || bay.shownDefinition.unitPrefab.GetComponent<GroundVehicle>() == null) return;
            // Only your own side's, as on the game's map: it does not show what state the enemy's are in.
            foreach (Airbase field in plane.NetworkHQ.GetAirbases())
                if (Destroyed(field)) wrecked.Add(field);
        }

        internal static void Draw(Aircraft plane)
        {
            if (Time.unscaledTime >= nextLook)
            {
                nextLook = Time.unscaledTime + LookEvery;
                Look(plane);
            }
            if (wrecked.Count == 0 || plane == null || plane.cockpit == null || !Ready())
            {
                if (root != null && root.activeSelf) root.SetActive(false);
                return;
            }
            if (!root.activeSelf) root.SetActive(true);

            spots.Clear();
            foreach (Airbase field in wrecked)
            {
                if (field == null) continue;
                Vector3 way = field.center.position - plane.transform.position;
                way.y = 0f;
                Spot s = new Spot();
                s.Bearing = CompassLayout.Bearing(way.x, way.z);
                s.Distance = way.magnitude;
                s.Range = UnitConverter.DistanceReading(s.Distance);
                s.Name = field.SavedAirbase != null && !string.IsNullOrEmpty(field.SavedAirbase.DisplayName) ? field.SavedAirbase.DisplayName : field.name;
                spots.Add(s);
            }
            spots.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            if (spots.Count > Most) spots.RemoveRange(Most, spots.Count - Most);

            bool flat = line == null;
            Vector3 centre, corner;
            if (flat)
            {
                Rect r = ((RectTransform)tape).rect;
                centre = Local(tape.TransformPoint(r.center));
                corner = Local(tape.TransformPoint(r.max));
            }
            else
            {
                Bounds b = tape.GetComponent<MeshRenderer>().localBounds;
                centre = Local(tape.TransformPoint(b.center));
                corner = Local(tape.TransformPoint(b.center + new Vector3(b.extents.x, b.extents.y, 0f)));
            }
            float wide = Mathf.Abs(corner.x - centre.x), high = Mathf.Abs(corner.y - centre.y);
            if (wide <= 0f) return;

            // Text on the 3D HUD is a tenth of a unit high per point of font size.
            float scale = style.transform.lossyScale.y / root.transform.lossyScale.y, size = style.fontSize * 0.8f;
            float tall = size * (flat ? 1f : 0.1f) * scale;
            List<Mark> marks = CompassLayout.Arrange(spots, plane.cockpit.transform.eulerAngles.y, tall * 0.6f / wide);
            for (int i = 0; i < marks.Count; i++)
            {
                if (i == signs.Count) signs.Add(Make(flat));
                Mark m = marks[i];
                Sign s = signs[i];
                Vector3 at = centre + new Vector3(m.Across * wide, m.Side == 0 ? high + tall * 0.4f : 0f, 0f);
                s.Diamond.gameObject.SetActive(m.Side == 0);
                if (m.Side == 0)
                {
                    s.Diamond.transform.localPosition = at;
                    if (flat)
                    {
                        ((Image)s.Diamond).rectTransform.sizeDelta = Vector2.one * tall * 0.5f;
                        ((Image)s.Diamond).color = style.color;
                    }
                    else
                    {
                        s.Diamond.transform.localScale = new Vector3(tall * 0.5f, tall * 0.5f, 1f);
                        HUDMeshRendererHelper.SetColor((MeshRenderer)s.Diamond, style.color);
                    }
                    at.y += tall * 0.5f;
                }
                else at.x += m.Side * tall * 0.6f;
                s.Text.gameObject.SetActive(m.Text != "");
                if (m.Text == "") continue;
                s.Text.rectTransform.pivot = new Vector2(m.Side == 0 ? 0.5f : m.Side < 0 ? 1f : 0f, m.Side == 0 ? 0f : 0.5f);
                s.Text.alignment = m.Side == 0 ? TextAlignmentOptions.Bottom : m.Side < 0 ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
                s.Text.transform.localPosition = at;
                s.Text.transform.localScale = Vector3.one * scale;
                s.Text.fontSize = size;
                s.Text.color = style.color;
                if (s.Text.text != m.Text) s.Text.text = m.Text;
            }
            for (int i = marks.Count; i < signs.Count; i++)
            {
                signs[i].Diamond.gameObject.SetActive(false);
                signs[i].Text.gameObject.SetActive(false);
            }
        }

        private static Vector3 Local(Vector3 world)
        {
            return root.transform.InverseTransformPoint(world);
        }

        // The game has a flat HUD and a 3D one, and the player can switch between them in flight.
        private static bool Ready()
        {
            HUDModeManager mode = SceneSingleton<HUDModeManager>.i;
            bool solid = mode != null && mode.IsPhysical3D;
            Transform now = null;
            if (solid)
            {
                PhysicalHUDRoot hud = SceneSingleton<PhysicalHUDRoot>.i;
                if (hud != null && hud.HUDCenterController != null && hud.HUDCenterController.CompassTapeRenderer != null) now = hud.HUDCenterController.CompassTapeRenderer.transform;
            }
            else
            {
                FlightHud hud = SceneSingleton<FlightHud>.i;
                RawImage image = hud != null ? (RawImage)flatTape.GetValue(hud) : null;
                if (image != null) now = image.transform;
            }
            if (now == null || !now.gameObject.activeInHierarchy) return false;
            if (root != null && now == tape && style != null && solid == (line != null)) return true;

            if (Time.unscaledTime < nextBuild) return false;
            nextBuild = Time.unscaledTime + 1f;
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            signs.Clear();
            tape = now;
            line = null;
            style = null;
            if (solid)
            {
                PhysicalAltitudeGauge gauge = UnityEngine.Object.FindFirstObjectByType<PhysicalAltitudeGauge>(FindObjectsInactive.Include);
                PhysicalAirbaseOverlay overlay = UnityEngine.Object.FindFirstObjectByType<PhysicalAirbaseOverlay>(FindObjectsInactive.Include);
                if (gauge == null || overlay == null) return false;
                style = (TMP_Text)solidText.GetValue(gauge);
                line = (MeshRenderer)solidLine.GetValue(overlay);
                if (style == null || line == null) return false;
                root = new GameObject("DropSightCompass");
                root.transform.SetParent(SceneSingleton<PhysicalHUDRoot>.i.HUDCenterController.transform, false);
            }
            else
            {
                Altitude gauge = UnityEngine.Object.FindFirstObjectByType<Altitude>(FindObjectsInactive.Include);
                if (gauge == null) return false;
                style = (TMP_Text)flatText.GetValue(gauge);
                if (style == null) return false;
                root = new GameObject("DropSightCompass", typeof(RectTransform));
                root.transform.SetParent(tape, false);
            }
            return true;
        }

        private static Sign Make(bool flat)
        {
            Sign s = new Sign();
            if (flat)
            {
                s.Diamond = Draw2D.NewImage("Diamond", root.transform, null);
            }
            else
            {
                MeshRenderer copy = Copy(line);
                MaterialPropertyBlock block = new MaterialPropertyBlock(); // not copied by Instantiate
                line.GetPropertyBlock(block);
                copy.SetPropertyBlock(block);
                copy.enabled = true;
                s.Diamond = copy;
            }
            s.Diamond.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            s.Text = Copy(style);
            s.Text.name = "Airfield";
            s.Text.enabled = true;
            s.Text.enableAutoSizing = false;
            s.Text.textWrappingMode = TextWrappingModes.NoWrap;
            s.Text.overflowMode = TextOverflowModes.Overflow;
            s.Text.raycastTarget = false;
            s.Text.rectTransform.anchorMin = s.Text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            s.Text.rectTransform.sizeDelta = Vector2.zero;
            s.Text.transform.localRotation = Quaternion.identity;
            s.Text.text = "";
            return s;
        }

        // Copies one visual without its children or any game scripts on it, under an inactive parent so those never start.
        private static T Copy<T>(T source) where T : Component
        {
            GameObject bench = new GameObject("DropSightBench");
            bench.SetActive(false);
            T copy = UnityEngine.Object.Instantiate(source.gameObject, bench.transform, false).GetComponent<T>();
            foreach (MonoBehaviour script in copy.GetComponents<MonoBehaviour>())
                if (script != null && !(script is TMP_Text)) UnityEngine.Object.DestroyImmediate(script);
            for (int i = copy.transform.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(copy.transform.GetChild(i).gameObject);
            copy.transform.SetParent(root.transform, false);
            copy.gameObject.SetActive(true);
            UnityEngine.Object.Destroy(bench);
            return copy;
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DropSight
{
    // The bombsight: a camera under the aircraft that keeps the landing point in its middle. Up in the picture
    // is the way you are flying, so the ground comes in from the top. It is shown either in a panel on screen
    // or at a fixed place in the cockpit, where you only see it when you look there. With Tactical Map MFD it also
    // has a page of its own beside the full-size map.
    internal static class SightView
    {
        private const int Pixels = 512;
        private static GameObject rig, panel;
        private static Camera camera;
        private static ColorAdjustments picture;
        private static RenderTexture texture;
        private static Picture own, page; // in our panel, and on the MFD page
        private static RectTransform frame { get { return own.Frame; } }
        private static Text label { get { return own.Label; } }
        private static Text scale { get { return own.Scale; } }
        private static float nextFrame;
        private static Vector3 heading;
        private static Aircraft seat; // the aircraft whose cockpit the panel is in, or null for a place on screen

        // The camera's picture with the cross and the readings on it.
        private class Picture
        {
            public RectTransform Frame;
            public RawImage View;
            public Image[] Marks;
            public Text Label, Scale;

            public void Write(Prediction p)
            {
                Color colour = MapMarker.Colour(p);
                foreach (Image m in Marks) m.color = colour;
                Label.color = Scale.color = colour;
                Label.text = Plugin.Describe(p);
                Scale.text = UnitConverter.DistanceReading(Plugin.ViewWidth.Value) + " wide";
            }
        }

        internal static void Remove()
        {
            Canvas.willRenderCanvases -= Follow;
            seat = null;
            if (rig != null) Object.Destroy(rig);
            if (panel != null) Object.Destroy(panel);
            if (texture != null)
            {
                texture.Release();
                Object.Destroy(texture);
            }
            rig = panel = null;
            own = null; // the MFD page stays, it belongs to the map
            camera = null;
            picture = null;
            texture = null;
        }

        internal static void Hide()
        {
            seat = null;
            if (rig != null && rig.activeSelf) rig.SetActive(false);
            if (panel != null && panel.activeSelf) panel.SetActive(false);
        }

        // On the MFD page, which is only there with the full-size map open. Without a prediction it says what is missing.
        internal static void DrawPage(Aircraft plane, Prediction p)
        {
            seat = null;
            if (panel != null && panel.activeSelf) panel.SetActive(false);
            if (page == null || page.Frame == null) return;
            bool on = p != null;
            if (page.View.enabled != on)
            {
                page.View.enabled = page.Scale.enabled = on;
                foreach (Image m in page.Marks) m.enabled = on;
            }
            if (!on)
            {
                Hide();
                page.Label.color = Color.white;
                page.Label.text = plane == null ? "NO AIRCRAFT" : "SELECT CARGO IN FLIGHT";
                return;
            }
            Ready();
            page.View.texture = texture;
            if (!rig.activeSelf) rig.SetActive(true);
            Aim(plane, p);
            Shoot();
            page.Write(p);
        }

        internal static void BuildPage(RectTransform parent, Vector2 middle, float size)
        {
            page = BuildPicture(parent);
            page.Frame.anchorMin = page.Frame.anchorMax = page.Frame.pivot = new Vector2(0.5f, 0.5f);
            page.Frame.anchoredPosition = middle;
            page.Frame.sizeDelta = new Vector2(size, size);
            page.View.enabled = page.Scale.enabled = false;
            foreach (Image m in page.Marks) m.enabled = false;
        }

        private static void Ready()
        {
            if (rig != null && panel != null) return;
            Remove();
            BuildCamera();
            BuildPanel();
            panel.SetActive(false);
        }

        // Drawing it less often than the main view is cheaper, but the ground then moves in visible steps.
        private static void Shoot()
        {
            int limit = Plugin.ViewRate.Value;
            camera.enabled = limit <= 0 || Time.unscaledTime >= nextFrame;
            if (camera.enabled && limit > 0) nextFrame = Time.unscaledTime + 1f / limit;
        }

        internal static void Draw(Aircraft plane, Prediction p, bool cockpit)
        {
            Ready();
            if (!rig.activeSelf) rig.SetActive(true);
            if (!panel.activeSelf) panel.SetActive(true);

            seat = cockpit ? plane : null;
            bool seen = true;
            if (cockpit) seen = InCockpit();
            else
            {
                float across = Plugin.ViewSize.Value;
                Vector2 corner = new Vector2(Plugin.ViewX.Value, Plugin.ViewY.Value);
                frame.anchorMin = frame.anchorMax = frame.pivot = corner; // 0 to 1 always keeps it all on screen
                frame.anchoredPosition = Vector2.zero;
                frame.localRotation = Quaternion.identity;
                frame.sizeDelta = new Vector2(across, across);
                label.fontSize = 15;
                scale.fontSize = 13;
            }
            if (frame.gameObject.activeSelf != seen) frame.gameObject.SetActive(seen);

            Aim(plane, p);
            if (!seen)
            {
                camera.enabled = false; // costs nothing while you look elsewhere
                return;
            }
            Shoot();
            own.Write(p);
        }

        // Again once every LateUpdate is done, when your view has its final direction for this frame.
        private static void Follow()
        {
            if (seat != null && own != null && frame != null && frame.gameObject.activeSelf) InCockpit();
        }

        // Puts the panel where its place in the cockpit appears on screen. Returns whether any of it is in view.
        // It is drawn on the screen rather than into the world, so that the cockpit does not cover it and the
        // game's exposure and glow leave the picture alone.
        private static bool InCockpit()
        {
            CameraStateManager view = SceneSingleton<CameraStateManager>.i;
            if (view == null || view.mainCamera == null || seat.cockpit == null) return false;
            Transform eye = view.mainCamera.transform;
            Quaternion place = seat.cockpit.transform.rotation * Quaternion.Euler(Plugin.SeatDown.Value, -Plugin.SeatLeft.Value, 0f);
            Quaternion toView = Quaternion.Inverse(eye.rotation);
            Vector3 at = toView * (place * Vector3.forward), up = toView * (place * Vector3.up);
            if (at.z < 0.1f) return false;

            const float half = 540f; // the canvas is always 1080 high
            float focal = half / Mathf.Tan(view.mainCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float size = 2f * focal * Mathf.Tan(Plugin.SeatSize.Value * 0.5f * Mathf.Deg2Rad);
            Vector2 spot = new Vector2(at.x, at.y) * (focal / at.z);
            Vector2 lean = new Vector2(up.x, up.y) * at.z - new Vector2(at.x, at.y) * up.z;
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
            frame.anchoredPosition = spot;
            frame.sizeDelta = new Vector2(size, size);
            frame.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(-lean.x, lean.y) * Mathf.Rad2Deg);
            label.fontSize = Mathf.Clamp(Mathf.RoundToInt(size * 0.05f), 8, 60);
            scale.fontSize = Mathf.Clamp(Mathf.RoundToInt(size * 0.043f), 8, 60);
            float reach = size * 0.71f; // to a corner
            return Mathf.Abs(spot.x) - reach < half * view.mainCamera.aspect && Mathf.Abs(spot.y) - reach < half;
        }

        private static void Aim(Aircraft plane, Prediction p)
        {
            Vector3 eye = plane.transform.position;
            Vector3 to = Sight.Shown.ToLocalPosition() - eye;
            float distance = Mathf.Max(1f, to.magnitude);
            Vector3 ahead = plane.rb.linearVelocity;
            ahead.y = 0f;
            if (ahead.sqrMagnitude < 1f) ahead = plane.transform.forward;
            ahead.Normalize();
            // Eased, as the slightest change of course would otherwise turn the whole picture at once.
            heading = Vector3.Dot(heading, ahead) < 0.5f ? ahead : Vector3.Slerp(heading, ahead, 1f - Mathf.Exp(-Time.deltaTime / 0.4f));
            camera.transform.position = eye;
            // The small upward part keeps "up" defined when looking almost level along the flight path.
            camera.transform.rotation = Quaternion.LookRotation(to, heading + Vector3.up * 0.2f);
            camera.fieldOfView = Mathf.Clamp(2f * Mathf.Atan2(Plugin.ViewWidth.Value * 0.5f, distance) * Mathf.Rad2Deg, 0.25f, 75f);
            // Starts beyond the aircraft itself, so it looks straight through its own fuselage.
            camera.nearClipPlane = Mathf.Min(plane.maxRadius + 2f, distance * 0.5f);

            // The game's own settings for its targeting camera: normal by day, brightened grey at night.
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (picture == null || level == null) return;
            bool night = level.timeOfDay < 6f || level.timeOfDay > 18f;
            float light = Mathf.InverseLerp(0.02f, 0.4f, level.GetAmbientLight());
            picture.saturation.overrideState = night;
            picture.postExposure.value = night ? Mathf.Lerp(3f, -0.5f, light) : Mathf.Lerp(0.5f, -1f, light);
            picture.contrast.value = night ? 1f : 5f;
        }

        // A copy of the game's targeting camera, so that the picture is made the same way.
        private static void BuildCamera()
        {
            rig = Object.Instantiate(GameAssets.i.targetCam);
            rig.name = "DropSightCamera";
            Camera[] cameras = rig.GetComponentsInChildren<Camera>(true);
            camera = cameras[0];
            for (int i = 1; i < cameras.Length; i++) cameras[i].enabled = false; // draws the target box
            UniversalAdditionalCameraData data = camera.GetComponent<UniversalAdditionalCameraData>();
            if (data != null && data.renderType == CameraRenderType.Base && data.cameraStack != null) data.cameraStack.Clear();
            texture = new RenderTexture(Pixels, Pixels, 24);
            camera.targetTexture = texture;
            camera.aspect = 1f;
            camera.farClipPlane = 60000f;
            Volume volume = camera.GetComponentInChildren<Volume>(true);
            if (volume != null)
            {
                volume.enabled = true;
                volume.profile.TryGet(out picture);
            }
        }

        private static void BuildPanel()
        {
            panel = new GameObject("DropSightPanel");
            Canvas canvas = panel.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -10; // under the game's menus
            CanvasScaler scaler = panel.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            own = BuildPicture(panel.transform);
            Canvas.willRenderCanvases += Follow;
        }

        private static Picture BuildPicture(Transform parent)
        {
            Picture made = new Picture();
            RectTransform frame = made.Frame = Draw2D.NewImage("Frame", parent, null).rectTransform;
            frame.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.8f);

            GameObject view = new GameObject("View", typeof(RectTransform));
            view.transform.SetParent(frame, false);
            RawImage raw = made.View = view.AddComponent<RawImage>();
            raw.texture = texture;
            raw.raycastTarget = false;
            Span(raw.rectTransform, Vector2.zero, Vector2.one, 2f);

            // A cross with an open middle, and a dot on the exact spot.
            Image[] marks = made.Marks = new Image[5];
            for (int i = 0; i < 4; i++) marks[i] = Draw2D.NewImage("Hair", frame, null);
            Hair(marks[0], new Vector2(0.1f, 0.5f), new Vector2(0.45f, 0.5f));
            Hair(marks[1], new Vector2(0.55f, 0.5f), new Vector2(0.9f, 0.5f));
            Hair(marks[2], new Vector2(0.5f, 0.1f), new Vector2(0.5f, 0.45f));
            Hair(marks[3], new Vector2(0.5f, 0.55f), new Vector2(0.5f, 0.9f));
            marks[4] = Draw2D.NewImage("Dot", frame, Draw2D.Disc);
            marks[4].rectTransform.sizeDelta = new Vector2(5f, 5f);

            Text label = made.Label = Draw2D.NewText("Label", frame, 15);
            label.alignment = TextAnchor.LowerLeft;
            Span(label.rectTransform, Vector2.zero, Vector2.one, 7f);
            Text scale = made.Scale = Draw2D.NewText("Scale", frame, 13);
            scale.alignment = TextAnchor.UpperRight;
            Span(scale.rectTransform, Vector2.zero, Vector2.one, 7f);
            return made;
        }

        private static void Span(RectTransform r, Vector2 min, Vector2 max, float margin)
        {
            r.anchorMin = min;
            r.anchorMax = max;
            r.offsetMin = new Vector2(margin, margin);
            r.offsetMax = new Vector2(-margin, -margin);
        }

        private static void Hair(Image image, Vector2 min, Vector2 max)
        {
            RectTransform r = image.rectTransform;
            r.anchorMin = min;
            r.anchorMax = max;
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(min.x == max.x ? 1.5f : 0f, min.y == max.y ? 1.5f : 0f);
        }
    }
}

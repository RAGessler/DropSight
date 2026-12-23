using NuclearOption.UIStyleSystem;
using UnityEngine;
using UnityEngine.UI;

namespace DropSight
{
    // The landing point on the map and minimap: a ring and dot, with a line from the aircraft.
    internal static class MapMarker
    {
        private static GameObject root;
        private static Image rim, line, ring, dot;
        private static Text label;

        internal static void Remove()
        {
            if (root != null) Object.Destroy(root);
            root = null;
        }

        internal static void Draw(Aircraft plane, Prediction p)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            bool show = plane != null && p != null && map != null && map.mapImage != null && map.iconLayer != null
                && (DynamicMap.mapMaximized ? Plugin.OnMap : Plugin.OnMinimap).Value;
            if (!show)
            {
                if (root != null && root.activeSelf) root.SetActive(false);
                return;
            }
            if (root == null) Build(map);
            if (!root.activeSelf) root.SetActive(true);

            // One screen-size unit, whatever the zoom.
            float pixel = (DynamicMap.mapMaximized ? 1f : 0.7f) / Mathf.Max(0.0001f, map.mapImage.transform.localScale.x);
            Vector2 at = Flat(Sight.Shown.AsVector3()) * map.mapDisplayFactor;
            Vector2 from = Flat(plane.transform.position.ToGlobalPosition().AsVector3()) * map.mapDisplayFactor;
            Color colour = Colour(p);

            Vector2 way = at - from;
            float length = way.magnitude - 7f * pixel; // stops at the ring
            Stretch(rim, from, way.normalized, length, 3f * pixel, new Color(0f, 0f, 0f, 0.7f));
            Stretch(line, from, way.normalized, length, 1.5f * pixel, colour);
            Place(ring, at, 16f * pixel, colour);
            Place(dot, at, 4f * pixel, colour);

            label.enabled = DynamicMap.mapMaximized;
            if (!label.enabled) return;
            label.text = Plugin.Describe(p);
            label.color = colour;
            label.rectTransform.localPosition = at + new Vector2(14f * pixel, 0f);
            label.rectTransform.localScale = Vector3.one * pixel;
        }

        internal static Color Colour(Prediction p)
        {
            ColorTheme theme = ThemeManager.Active.ColorTheme;
            return p.Water ? theme.Alert : theme.MapIconFriendlySelected;
        }

        private static Vector2 Flat(Vector3 v)
        {
            return new Vector2(v.x, v.z);
        }

        private static void Place(Image image, Vector2 at, float size, Color colour)
        {
            image.rectTransform.localPosition = at;
            image.rectTransform.sizeDelta = new Vector2(size, size);
            image.color = colour;
        }

        private static void Stretch(Image image, Vector2 from, Vector2 way, float length, float width, Color colour)
        {
            image.enabled = length > 0f;
            if (!image.enabled) return;
            image.rectTransform.localPosition = from + way * (length * 0.5f);
            image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg);
            image.rectTransform.sizeDelta = new Vector2(length, width);
            image.color = colour;
        }

        private static void Build(DynamicMap map)
        {
            root = new GameObject("DropSightMark", typeof(RectTransform));
            root.transform.SetParent(map.iconLayer.transform, false);
            root.transform.localPosition = Vector3.zero; // the map's origin is the world's
            rim = Draw2D.NewImage("Rim", root.transform, null);
            line = Draw2D.NewImage("Line", root.transform, null);
            ring = Draw2D.NewImage("Ring", root.transform, Draw2D.Ring);
            dot = Draw2D.NewImage("Dot", root.transform, Draw2D.Disc);
            label = Draw2D.NewText("Label", root.transform, 14);
            label.alignment = TextAnchor.MiddleLeft;
            label.rectTransform.pivot = new Vector2(0f, 0.5f);
        }
    }

    internal static class Draw2D
    {
        private static Sprite ring, disc;

        internal static Sprite Ring { get { return ring != null ? ring : ring = Circle(0.72f); } }
        internal static Sprite Disc { get { return disc != null ? disc : disc = Circle(0f); } }

        // White, with a soft edge. The ring has a dark rim so it shows on any map colour.
        private static Sprite Circle(float inner)
        {
            const int size = 64;
            Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            t.hideFlags = HideFlags.HideAndDontSave;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float r = new Vector2(x - size * 0.5f + 0.5f, y - size * 0.5f + 0.5f).magnitude / (size * 0.5f);
                    float outside = Mathf.Clamp01((1f - r) * 16f), inside = inner <= 0f ? 1f : Mathf.Clamp01((r - inner) * 16f);
                    float bright = inner <= 0f ? 1f : Mathf.Clamp01((0.94f - r) * 16f) * Mathf.Clamp01((r - inner - 0.05f) * 16f);
                    t.SetPixel(x, y, new Color(bright, bright, bright, outside * inside));
                }
            t.Apply();
            Sprite s = Sprite.Create(t, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }

        internal static Image NewImage(string name, Transform parent, Sprite sprite)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Image image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false; // never in the way of clicks
            return image;
        }

        internal static Text NewText(string name, Transform parent, int size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Text text = go.AddComponent<Text>();
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            Font font = null;
            if (map != null)
                foreach (Text sample in map.GetComponentsInChildren<Text>(true))
                {
                    if (sample.font == null || sample.font.name == "Arial" || sample.font.name == "LegacyRuntime") continue; // some map labels use Unity's own
                    font = sample.font;
                    break;
                }
            text.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            go.AddComponent<Outline>().effectColor = Color.black;
            return text;
        }
    }
}

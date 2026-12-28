using System;
using System.Collections.Generic;

namespace DropSight
{
    // One airfield as seen from the aircraft.
    internal struct Spot
    {
        public float Bearing, Distance;
        public string Name, Range; // Range is the distance as the game writes it
    }

    // One thing to draw at the compass tape. Across is in half-widths of the tape, 0 in the middle.
    internal struct Mark
    {
        public float Across;
        public int Side; // -1 or 1: text beside that end of the tape, 0: a diamond on it with the text above
        public string Text; // may be empty
    }

    // Decides what is written where. Needs nothing from the game, so the tests can run it.
    internal static class CompassLayout
    {
        internal const float HalfSpan = 45f; // the game's tape shows 90 degrees

        internal static float Bearing(float east, float north)
        {
            float b = (float)(Math.Atan2(east, north) * 180.0 / Math.PI);
            return b < 0f ? b + 360f : b;
        }

        // Degrees to turn from one heading to another, right positive, -180 to 180.
        internal static float Turn(float from, float to)
        {
            float t = (to - from) % 360f;
            return t > 180f ? t - 360f : t < -180f ? t + 360f : t;
        }

        internal static string Heading(float bearing)
        {
            return ((int)Math.Round(bearing) % 360).ToString("000");
        }

        // Nearest first. The nearest gets its name and distance, the others only their heading. A heading that would cover
        // a nearer one's is left out, but its diamond stays. letter is the width of one character in half-widths.
        internal static List<Mark> Arrange(List<Spot> spots, float heading, float letter)
        {
            List<Mark> marks = new List<Mark>();
            List<float> taken = new List<float>(); // left and right ends of the text above the tape
            string left = "", right = "";
            string leftName = "", rightName = "";
            for (int i = 0; i < spots.Count; i++)
            {
                Spot s = spots[i];
                float turn = Turn(heading, s.Bearing);
                string brief = Heading(s.Bearing) + (i == 0 ? " " + s.Range : "");
                if (Math.Abs(turn) > HalfSpan)
                {
                    if (turn < 0f)
                    {
                        left += (left == "" ? "< " : "  ") + brief;
                        if (i == 0) leftName = s.Name + "\n";
                    }
                    else
                    {
                        right += (right == "" ? "" : "  ") + brief;
                        if (i == 0) rightName = s.Name + "\n";
                    }
                    continue;
                }
                Mark m = new Mark();
                m.Across = turn / HalfSpan;
                float half = brief.Length * letter * 0.5f; // the name has a line of its own above
                float from = m.Across - half - letter * 0.5f, to = m.Across + half + letter * 0.5f;
                bool free = true;
                for (int k = 0; k < taken.Count; k += 2) if (from < taken[k + 1] && to > taken[k]) free = false;
                m.Text = !free ? "" : i == 0 ? s.Name + "\n" + brief : brief;
                if (free)
                {
                    taken.Add(from);
                    taken.Add(to);
                }
                marks.Add(m);
            }
            if (left != "") marks.Add(new Mark { Across = -1f, Side = -1, Text = leftName + left });
            if (right != "") marks.Add(new Mark { Across = 1f, Side = 1, Text = rightName + right + " >" });
            return marks;
        }
    }
}

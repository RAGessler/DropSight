using System;
using UnityEngine;

namespace DropSight
{
    // Checks the prediction against a separate, plain copy of the game's parachute code that takes every
    // physics step to the ground with each chute on its own. The chute numbers are made up but plausible.
    internal static class Tests
    {
        private static int failed;

        private static void Main()
        {
            foreach (float height in new[] { 150f, 1000f, 5000f, 9000f })
                foreach (float windSpeed in new[] { 0f, 8f, 20f })
                    foreach (int chutes in new[] { 1, 6 })
                        foreach (float climb in new[] { 0f, 25f })
                            Compare(height, windSpeed, chutes, climb);

            NoChute();
            Slope();
            Compass();
            Console.WriteLine(failed == 0 ? "all tests passed" : failed + " FAILED");
            Environment.Exit(failed);
        }

        private static Spot At(float bearing, string name)
        {
            Spot s = new Spot();
            s.Bearing = bearing;
            s.Name = name;
            s.Range = "9km";
            return s;
        }

        private static void Compass()
        {
            Check(CompassLayout.Bearing(0f, 1f) == 0f && Mathf.Abs(CompassLayout.Bearing(1f, 0f) - 90f) < 0.01f && Mathf.Abs(CompassLayout.Bearing(-1f, 0f) - 270f) < 0.01f, "bearings");
            Check(CompassLayout.Turn(350f, 10f) == 20f && CompassLayout.Turn(10f, 350f) == -20f && CompassLayout.Turn(0f, 270f) == -90f, "turns across north");
            Check(CompassLayout.Heading(359.7f) == "000" && CompassLayout.Heading(7f) == "007", "headings");

            // Flying 350: one on the tape, one left of it, two right of it.
            var spots = new System.Collections.Generic.List<Spot> { At(12.5f, "Near"), At(200f, "B"), At(60f, "C"), At(90f, "D") };
            var marks = CompassLayout.Arrange(spots, 350f, 0.04f);
            Check(marks.Count == 3, "four airfields in three marks");
            Check(marks[0].Side == 0 && Mathf.Abs(marks[0].Across - 0.5f) < 0.001f && marks[0].Text == "Near\n012 9km", "nearest has name and distance");
            Check(marks[1].Side == -1 && marks[1].Text == "< 200", "text for the left");
            Check(marks[2].Side == 1 && marks[2].Text == "060  090 >", "text for the right");

            // Close together: the further one keeps its diamond but not its text.
            marks = CompassLayout.Arrange(new System.Collections.Generic.List<Spot> { At(0f, "Near"), At(3f, "B"), At(30f, "C") }, 0f, 0.04f);
            Check(marks.Count == 3 && marks[1].Text == "" && marks[2].Text == "030", "overlap");

            // A long name is on a line of its own, so it does not push out the headings beside it.
            marks = CompassLayout.Arrange(new System.Collections.Generic.List<Spot> { At(0f, "South Boscali General Aviation"), At(18f, "B") }, 0f, 0.04f);
            Check(marks[1].Text == "018", "long name");

            marks = CompassLayout.Arrange(new System.Collections.Generic.List<Spot> { At(180f, "Behind") }, 10f, 0.04f);
            Check(marks.Count == 1 && marks[0].Side == 1 && marks[0].Text == "Behind\n180 9km >", "straight behind");
        }

        private static float Density(float y) { return Mathf.Exp(-y / 8500f); }
        private static float Curve(float open) { return 0.02f + 0.98f * open * open; }

        private static CargoSpec Spec(int chutes)
        {
            CargoSpec c = new CargoSpec();
            c.Mass = 3000f * chutes;
            c.HasChute = true;
            c.ChuteDelay = 1f;
            c.CanopyMass = 50f * chutes;
            c.LineSpring = 5000f * chutes;
            c.LineSlack = 15f;
            c.OpenRate = 0.5f;
            c.MaxDrag = c.Mass / 0.8f;
            c.ChuteDrag = Curve;
            c.BodyDrag = 0.0005f;
            return c;
        }

        private static Surface Flat(Vector3 a, Vector3 b, out Vector3 hit)
        {
            hit = b;
            if (b.y > 0f) return Surface.None;
            hit = Vector3.Lerp(a, b, a.y / (a.y - b.y));
            return Surface.Ground;
        }

        private static void Compare(float height, float windSpeed, int chutes, float climb)
        {
            CargoSpec c = Spec(chutes);
            Vector3 pos = new Vector3(0f, height, 0f), vel = new Vector3(0f, climb, 150f), wind = new Vector3(windSpeed, 0f, 0f);
            Landing fast;
            bool ok = Fall.Run(c, pos, vel, wind, 9.81f, 0.02f, Density, Flat, out fast);
            float time;
            Vector3 full = Game(c, chutes, pos, vel, wind, out time);
            float off = (fast.Point - full).magnitude;
            // The long glide is a straight line through the swings, so allow 1.5% of the way travelled.
            Check(ok && off < 5f + 0.015f * full.magnitude && Mathf.Abs(fast.Time - time) < 1f + 0.015f * time,
                "from " + height + " m, wind " + windSpeed + ", " + chutes + " chute(s), climbing " + climb + ": lands " + full.z.ToString("F0") + " m ahead, "
                + full.x.ToString("F0") + " m downwind after " + time.ToString("F0") + " s, prediction off by " + off.ToString("F2") + " m");
        }

        private static Vector3 Game(CargoSpec c, int n, Vector3 pos, Vector3 vel, Vector3 wind, out float time)
        {
            const float dt = 0.02f;
            Vector3[] canopy = new Vector3[n], cv = new Vector3[n];
            float[] open = new float[n], full = new float[n];
            for (int i = 0; i < n; i++) full[i] = c.Mass / (0.8f * n);
            float still = 0f;
            bool deployed = false;
            for (time = 0f; pos.y > 0f; time += dt)
            {
                Vector3 force = Vector3.zero;
                Vector3 rel = vel - wind;
                force -= rel.normalized * (rel.sqrMagnitude * c.BodyDrag * c.Mass);
                if (time >= c.ChuteDelay)
                {
                    still = Mathf.Abs(vel.y) < 1f ? still + dt : 0f;
                    for (int i = 0; i < n; i++)
                    {
                        if (!deployed) { canopy[i] = pos - vel.normalized * 2f; cv[i] = vel; }
                        Vector3 line = canopy[i] - pos;
                        float tension = Mathf.Max(line.magnitude - c.LineSlack, 0f) * (c.LineSpring / n);
                        Vector3 air = cv[i] - wind;
                        float drag = full[i] * Curve(open[i]) * Density(pos.y);
                        float m = c.CanopyMass / n;
                        Vector3 f = Vector3.down * (m * 9.81f) - line.normalized * tension - air * drag;
                        if (still > 0f)
                        {
                            open[i] = Mathf.Lerp(open[i], 0f, 0.5f * dt);
                            full[i] = Mathf.Lerp(full[i], 0f, dt);
                        }
                        else
                        {
                            open[i] = Mathf.Clamp01(open[i] + Mathf.Min(air.magnitude * 0.03f, c.OpenRate) * dt);
                            force += line.normalized * Mathf.Min(tension, c.Mass * 200f);
                        }
                        cv[i] += f / m * dt;
                        canopy[i] += cv[i] * dt;
                        Vector3 side = canopy[i] - pos + wind.normalized;
                        side.y = 0f;
                        canopy[i] += (side.normalized - Vector3.up) * dt / (1f + still);
                    }
                    deployed = true;
                }
                vel += (force / c.Mass + Vector3.down * 9.81f) * dt;
                pos += vel * dt;
            }
            return pos;
        }

        // Without chute or drag it has to be the textbook parabola.
        private static void NoChute()
        {
            Landing l;
            bool ok = Fall.Run(new CargoSpec(), new Vector3(0f, 1000f, 0f), new Vector3(0f, 0f, 100f), new Vector3(9f, 0f, 0f), 9.81f, 0.02f, Density, Flat, out l);
            float t = Mathf.Sqrt(2000f / 9.81f);
            Check(ok && Mathf.Abs(l.Time - t) < 0.1f && Mathf.Abs(l.Point.z - 100f * t) < 5f && l.Point.x == 0f, "no chute, " + l.Time.ToString("F1") + " s against " + t.ToString("F1") + " s");
        }

        // A hill in the way has to stop it early.
        private static void Slope()
        {
            Landing l;
            GroundCheck wall = delegate (Vector3 a, Vector3 b, out Vector3 hit)
            {
                hit = b;
                if (b.x < 500f) return Surface.None;
                hit = Vector3.Lerp(a, b, (500f - a.x) / (b.x - a.x));
                return Surface.Water;
            };
            bool ok = Fall.Run(Spec(2), new Vector3(0f, 5000f, 0f), new Vector3(0f, 0f, 100f), new Vector3(10f, 0f, 0f), 9.81f, 0.02f, Density, wall, out l);
            Check(ok && l.Water && Mathf.Abs(l.Point.x - 500f) < 0.1f && l.Point.y > 1000f, "stops at the first thing in the way");
        }

        private static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
            if (!ok) failed++;
        }
    }
}

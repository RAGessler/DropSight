using System;
using UnityEngine;

namespace DropSight
{
    // What the game's parachute system needs to know about one kind of cargo. All chutes are taken together.
    internal class CargoSpec
    {
        public float Mass = 1000f;
        public float BodyDrag;      // deceleration per (m/s)^2
        public float Damping;       // the rigidbody's own linear damping
        public bool HasChute;
        public float ChuteDelay, CanopyMass, LineSpring, LineSlack, OpenRate, MaxDrag;
        public Func<float, float> ChuteDrag; // by how far the chute is open, 0 to 1
    }

    internal struct Landing
    {
        public Vector3 Point;
        public float Time;
        public bool Water;
    }

    internal enum Surface { None, Ground, Water }

    internal delegate Surface GroundCheck(Vector3 from, Vector3 to, out Vector3 hit);

    // Follows cargo from the ramp to the ground with the same steps as the game's Parachute.FixedUpdate.
    internal static class Fall
    {
        private const float MaxTime = 1800f; // a parachute drop from the ceiling takes many minutes
        private const float CheckEvery = 0.5f;

        // Cargo never stops swinging under its chutes, about 9 seconds a swing. Once the chutes have been open
        // for the first time, a straight line is fitted through the swings for the second, and followed down.
        private const float SettleTime = 10f, FitTime = 36f;

        internal static bool Run(CargoSpec c, Vector3 pos, Vector3 vel, Vector3 wind, float gravity, float dt,
            Func<float, float> airDensity, GroundCheck ground, out Landing landing)
        {
            landing = new Landing();
            Vector3 windDirection = wind.normalized;
            Vector3 canopy = Vector3.zero, canopyVel = Vector3.zero;
            float open = 0f, time = 0f, maxDrag = c.MaxDrag, landed = 0f;
            bool deployed = false;
            Vector3 checkedPos = pos;
            float checkedTime = 0f;
            float opened = 0f;
            int n = 0;
            double sumT = 0, sumTT = 0, sumX = 0, sumY = 0, sumZ = 0, sumTX = 0, sumTY = 0, sumTZ = 0;

            while (time < MaxTime)
            {
                Vector3 accel = new Vector3(0f, -gravity, 0f) - vel * c.Damping;
                Vector3 air = vel - wind;
                accel -= air * (air.magnitude * c.BodyDrag);

                if (c.HasChute && time >= c.ChuteDelay)
                {
                    if (!deployed)
                    {
                        deployed = true;
                        canopy = pos - vel.normalized * 2f;
                        canopyVel = vel;
                    }
                    // The game takes any moment of sinking or rising slower than 1 m/s for a landing: the lines go
                    // slack and the chutes lose drag for good. Dropped in a climb, cargo passes through that at the top.
                    landed = Mathf.Abs(vel.y) < 1f ? landed + dt : 0f;
                    Vector3 line = canopy - pos;
                    Vector3 along = line.normalized;
                    float tension = Mathf.Max(line.magnitude - c.LineSlack, 0f) * c.LineSpring;
                    Vector3 canopyAir = canopyVel - wind;
                    float drag = maxDrag * c.ChuteDrag(open) * airDensity(pos.y);
                    Vector3 force = new Vector3(0f, -9.81f * c.CanopyMass, 0f) - along * tension - canopyAir * drag;
                    if (landed == 0f)
                    {
                        open = Mathf.Clamp01(open + Mathf.Min(canopyAir.magnitude * 0.03f, c.OpenRate) * dt);
                        accel += along * (Mathf.Min(tension, c.Mass * 200f) / c.Mass);
                    }
                    else
                    {
                        open -= open * 0.5f * dt;
                        maxDrag -= maxDrag * dt;
                        // The sink rate changes, so start measuring it again.
                        opened = 0f;
                        n = 0;
                        sumT = sumTT = sumX = sumY = sumZ = sumTX = sumTY = sumTZ = 0;
                    }
                    canopyVel += force * (dt / c.CanopyMass);
                    canopy += canopyVel * dt;
                    // The game also slides the canopy 1 m/s downwind and 1 m/s down, whatever its speed.
                    // Over a long fall that is worth hundreds of metres.
                    Vector3 side = canopy - pos + windDirection;
                    side.y = 0f;
                    canopy += (side.normalized - Vector3.up) * (dt / (1f + landed));
                }

                vel += accel * dt;
                pos += vel * dt;
                time += dt;
                if (float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z)) return false;

                if (time - checkedTime >= CheckEvery)
                {
                    if (Touch(ground, checkedPos, pos, checkedTime, time, out landing)) return true;
                    checkedPos = pos;
                    checkedTime = time;
                }

                if (open < 1f) continue;
                if (opened == 0f) opened = time;
                if (time - opened < SettleTime) continue;
                n++;
                float t = time - opened;
                sumT += t;
                sumTT += (double)t * t;
                sumX += pos.x; sumTX += (double)t * pos.x;
                sumY += pos.y; sumTY += (double)t * pos.y;
                sumZ += pos.z; sumTZ += (double)t * pos.z;
                if (t < SettleTime + FitTime) continue;

                double spread = n * sumTT - sumT * sumT;
                Vector3 drift = new Vector3((float)((n * sumTX - sumT * sumX) / spread), (float)((n * sumTY - sumT * sumY) / spread),
                    (float)((n * sumTZ - sumT * sumZ) / spread));
                float sink = drift.y;
                drift.y = 0f;
                // Across the wind it only swings. In a dead calm it can glide any way the chutes happen to lean.
                if (windDirection != Vector3.zero) drift = Vector3.Dot(drift, windDirection) * windDirection;
                Vector3 middle = new Vector3((float)(sumX / n), (float)(sumY / n), (float)(sumZ / n));
                Vector3 centre = middle + drift * (float)(t - sumT / n);
                centre.y = pos.y;
                return Glide(centre, drift, (sink + 1f) * airDensity(middle.y), time, checkedPos, checkedTime, airDensity, ground, out landing);
            }
            return false;
        }

        // For the rest, usually most of the fall, only the air density still changes the sink rate.
        // "Drag" is the sink rate at sea level, without the 1 m/s the game adds itself.
        private static bool Glide(Vector3 pos, Vector3 vel, float drag, float time, Vector3 checkedPos, float checkedTime,
            Func<float, float> airDensity, GroundCheck ground, out Landing landing)
        {
            landing = new Landing();
            while (time < MaxTime)
            {
                vel.y = drag / Mathf.Max(0.01f, airDensity(pos.y)) - 1f;
                pos += vel;
                time += 1f;
                if (Touch(ground, checkedPos, pos, checkedTime, time, out landing)) return true;
                checkedPos = pos;
                checkedTime = time;
            }
            return false;
        }

        private static bool Touch(GroundCheck ground, Vector3 from, Vector3 to, float before, float after, out Landing landing)
        {
            landing = new Landing();
            Vector3 hit;
            Surface surface = ground(from, to, out hit);
            if (surface == Surface.None) return false;
            float whole = (to - from).magnitude;
            landing.Point = hit;
            landing.Time = Mathf.Lerp(before, after, whole < 0.001f ? 1f : (hit - from).magnitude / whole);
            landing.Water = surface == Surface.Water;
            return true;
        }
    }
}

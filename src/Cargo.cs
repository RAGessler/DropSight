using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DropSight
{
    // Where the next piece of cargo would land if it were dropped now.
    internal class Prediction
    {
        public UnitDefinition Cargo;
        public GlobalPosition Point;
        public Vector3 Drift; // how fast the point moves over the ground, for the frames between two predictions
        public float FallTime, SlideTime, DoorTime, Made;
        public bool Water;

        // From pressing the button to the cargo leaving the aircraft.
        public float Delay { get { return DoorTime + SlideTime; } }

        public GlobalPosition Now
        {
            get { return Point + Drift * (Time.timeSinceLevelLoad - Made); }
        }
    }

    internal static class Cargo
    {
        private const float RampGap = 5f; // how far past the hold the game lets airdropped cargo slide
        private static readonly Dictionary<UnitDefinition, CargoSpec> specs = new Dictionary<UnitDefinition, CargoSpec>();

        // Private game fields. Static construction fails once, at startup, if an update renamed one.
        private static readonly FieldInfo vehicleChute = Find(typeof(GroundVehicle), "parachuteSystem");
        private static readonly FieldInfo containerChute = Find(typeof(Container), "parachuteSystem");
        private static readonly FieldInfo containerDrag = Find(typeof(Container), "airDragCoef");
        private static readonly FieldInfo containerBox = Find(typeof(Container), "mainCollider");
        private static readonly FieldInfo chutes = Find(typeof(CargoDeploymentSystem), "listParachutes");
        private static readonly FieldInfo chuteDelay = Find(typeof(CargoDeploymentSystem), "chuteDelay");
        private static readonly FieldInfo descentRate = Find(typeof(CargoDeploymentSystem), "relativeDescentRate");
        private static readonly FieldInfo canopyMass = Find(typeof(Parachute), "canopyMass");
        private static readonly FieldInfo lineSpring = Find(typeof(Parachute), "lineSpring");
        private static readonly FieldInfo lineSlack = Find(typeof(Parachute), "lineSlackLength");
        private static readonly FieldInfo openRate = Find(typeof(Parachute), "openRate");
        private static readonly FieldInfo chuteDrag = Find(typeof(Parachute), "chuteDrag");

        private static FieldInfo Find(Type type, string name)
        {
            FieldInfo f = AccessTools.Field(type, name);
            if (f == null) throw new MissingFieldException(type.Name, name);
            return f;
        }

        // The bay the next press would empty, or null if cargo is not selected.
        internal static UnitCargo Selected(Aircraft plane)
        {
            WeaponStation station = plane.weaponManager != null ? plane.weaponManager.currentWeaponStation : null;
            if (station == null || !station.Cargo) return null;
            foreach (Weapon w in station.Weapons)
            {
                UnitCargo bay = w as UnitCargo;
                if (bay != null && bay.GetAmmoLoaded() > 0 && bay.IsAttached() && bay.shownDefinition != null) return bay;
            }
            return null;
        }

        internal static Prediction Predict(Aircraft plane, UnitCargo bay)
        {
            UnitDefinition cargo = bay.shownDefinition;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level == null || plane.rb == null) return null;
            CargoSpec spec;
            if (!specs.TryGetValue(cargo, out spec)) specs[cargo] = spec = Read(cargo);

            // It speeds up along the floor at 1 g until it is clear of the ramp, while the aircraft flies on.
            float slide = Mathf.Sqrt(2f * (cargo.length * 0.5f + RampGap) / 9.81f);
            float doors = Plugin.OnePress.Value ? Doors.TimeToOpen(bay) : 0f;
            Vector3 flight = plane.rb.linearVelocity;
            Vector3 start = bay.transform.TransformPoint(new Vector3(0f, cargo.spawnOffset.y, -(bay.CargoLimits.dimensions.z * 0.5f + RampGap)));
            start += flight * (doors + slide);
            Vector3 velocity = flight - bay.transform.forward * (9.81f * slide);

            AnimationCurve density = GameAssets.i.airDensityAltitude;
            float sea = start.y - start.GlobalY();
            Landing landing;
            if (!Fall.Run(spec, start, velocity, level.GetWind(), -Physics.gravity.y, Time.fixedDeltaTime,
                y => density.Evaluate((y - sea) * 0.001f), (Vector3 a, Vector3 b, out Vector3 hit) => Ground(a, b, sea, out hit), out landing)) return null;

            Prediction p = new Prediction();
            p.Cargo = cargo;
            p.Point = landing.Point.ToGlobalPosition();
            p.Drift = new Vector3(flight.x, 0f, flight.z);
            p.FallTime = landing.Time;
            p.SlideTime = slide;
            p.DoorTime = doors;
            p.Made = Time.timeSinceLevelLoad;
            p.Water = landing.Water;
            return p;
        }

        private static Surface Ground(Vector3 from, Vector3 to, float sea, out Vector3 point)
        {
            RaycastHit hit;
            // The same layers the game's own radar altimeter looks at.
            int mask = PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask | PhysicsLayers.WaterMask;
            if (Physics.Linecast(from, to, out hit, mask))
            {
                point = hit.point;
                return hit.collider.gameObject.layer == PhysicsLayers.Water ? Surface.Water : Surface.Ground;
            }
            point = to;
            if (to.y > sea) return Surface.None;
            if (from.y > sea) point = Vector3.Lerp(from, to, (from.y - sea) / (from.y - to.y));
            return Surface.Water;
        }

        private static CargoSpec Read(UnitDefinition cargo)
        {
            CargoSpec c = new CargoSpec();
            c.Mass = Mathf.Max(1f, cargo.mass);
            GameObject prefab = cargo.unitPrefab, system = null;
            Rigidbody body = prefab.GetComponent<Rigidbody>();
            if (body != null) c.Damping = body.linearDamping;
            Container container = prefab.GetComponent<Container>();
            GroundVehicle vehicle = prefab.GetComponent<GroundVehicle>();
            if (container != null)
            {
                BoxCollider box = (BoxCollider)containerBox.GetValue(container);
                float height = box != null ? box.size.y : cargo.height;
                c.BodyDrag = (float)containerDrag.GetValue(container) * height * height / c.Mass;
                system = (GameObject)containerChute.GetValue(container);
            }
            else if (vehicle != null) system = (GameObject)vehicleChute.GetValue(vehicle);

            CargoDeploymentSystem deploy = system != null ? system.GetComponent<CargoDeploymentSystem>() : null;
            List<Parachute> list = deploy != null ? (List<Parachute>)chutes.GetValue(deploy) : null;
            int count = 0;
            if (list != null && list.Count > 0)
            {
                Parachute one = list[0];
                AnimationCurve drag = (AnimationCurve)chuteDrag.GetValue(one);
                c.HasChute = true;
                c.ChuteDelay = (float)chuteDelay.GetValue(deploy);
                // The game gives a container its parachutes twice: when it appears in the air, and again when it
                // is told that it was airdropped. Vehicles only get the second set.
                int sets = container != null ? 2 : 1;
                count = list.Count * sets;
                c.CanopyMass = (float)canopyMass.GetValue(one) * count;
                c.LineSpring = (float)lineSpring.GetValue(one) * count;
                c.LineSlack = (float)lineSlack.GetValue(one);
                c.OpenRate = (float)openRate.GetValue(one);
                c.MaxDrag = c.Mass * sets / (float)descentRate.GetValue(deploy);
                c.ChuteDrag = drag.Evaluate;
            }
            Plugin.Log.LogInfo(cargo.unitName + ": " + c.Mass.ToString("F0") + " kg, " + (c.HasChute
                ? count + " chute(s), sinks at about " + (1f + 9.81f * c.Mass / (c.MaxDrag * c.ChuteDrag(1f))).ToString("F1") + " m/s at sea level"
                : "no parachute"));
            return c;
        }
    }
}

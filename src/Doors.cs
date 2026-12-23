using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DropSight
{
    // How long a bay's doors still need before the game lets cargo out.
    internal static class Doors
    {
        private const float Poll = 0.05f; // the game looks every 0.1 s whether they are open, so half that on average

        private static readonly FieldInfo hardpoint = Find(typeof(Weapon), "hardpoint");
        private static readonly FieldInfo openAmount = Find(typeof(BayDoor), "openAmount");
        private static readonly FieldInfo openSpeed = Find(typeof(BayDoor), "openSpeed");
        private static readonly FieldInfo rampNormal = Find(typeof(CargoRamp), "rampSurfaceNormal");
        private static readonly FieldInfo rampBase = Find(typeof(CargoRamp), "attachedPart");

        // A ramp is a real hinged part that trails behind its motor. By how much is measured at each drop.
        private static readonly Dictionary<string, float> lag = new Dictionary<string, float>();
        private static BayDoor watched;
        private static string watchedPlane;
        private static float pressed, expected;

        private static FieldInfo Find(Type type, string name)
        {
            FieldInfo f = AccessTools.Field(type, name);
            if (f == null) throw new MissingFieldException(type.Name, name);
            return f;
        }

        private static BayDoor Of(UnitCargo bay)
        {
            Hardpoint point = (Hardpoint)hardpoint.GetValue(bay);
            return point != null && point.bayDoors != null ? point.GetCargoDoor() : null;
        }

        internal static bool Open(UnitCargo bay)
        {
            BayDoor door = Of(bay);
            return door == null || door.IsOpen();
        }

        internal static float TimeToOpen(UnitCargo bay)
        {
            BayDoor door = Of(bay);
            if (door == null || door.IsOpen()) return 0f;
            float late;
            lag.TryGetValue(Plane(bay), out late);
            return Mathf.Max(0f, Travel(door) + late) + Poll;
        }

        private static float Travel(BayDoor door)
        {
            float speed = Mathf.Max(0.001f, (float)openSpeed.GetValue(door));
            CargoRamp ramp = door as CargoRamp;
            if (ramp == null) return Mathf.Max(0f, 0.9f - (float)openAmount.GetValue(door)) / speed;
            // A ramp counts as open once its floor faces more up than down. Its speed is in degrees.
            Vector3 floor = ((Transform)rampNormal.GetValue(ramp)).forward, up = ((AeroPart)rampBase.GetValue(ramp)).transform.up;
            return Mathf.Max(0f, Vector3.Angle(floor, up) - 90f) / speed;
        }

        private static string Plane(UnitCargo bay)
        {
            Aircraft plane = bay.GetAircraft();
            return (plane != null ? plane.definition.unitName : "") + "/" + Of(bay).name;
        }

        internal static void Pressed(UnitCargo bay)
        {
            BayDoor door = Of(bay);
            if (door == null || watched == door) return;
            watched = door;
            watchedPlane = Plane(bay);
            pressed = Time.timeSinceLevelLoad;
            expected = Travel(door);
        }

        internal static void Watch()
        {
            if (ReferenceEquals(watched, null)) return;
            float took = Time.timeSinceLevelLoad - pressed;
            if (watched != null && !watched.IsOpen() && took >= 0f && took < 30f) return;
            if (watched != null && took >= 0f && took < 30f)
            {
                lag[watchedPlane] = took - expected;
                Plugin.Log.LogInfo(watchedPlane + " took " + took.ToString("F2") + " s to open (" + expected.ToString("F2") + " s by its motor)");
            }
            watched = null;
        }
    }

    // With closed doors the game only opens them. Its own drop command, though, opens them and then waits
    // for them, on any host, so in flight that is sent straight away.
    [HarmonyPatch(typeof(UnitCargo), "Fire")]
    internal static class FirePatch
    {
        private static bool Prefix(UnitCargo __instance, Unit owner, WeaponStation weaponStation)
        {
            try
            {
                Aircraft plane = owner as Aircraft;
                if (!Plugin.OnePress.Value || plane == null || plane.radarAlt <= 5f || !GameManager.IsLocalAircraft(plane)
                    || __instance.GetAmmoLoaded() <= 0 || Doors.Open(__instance)) return true;
                int index = weaponStation.Weapons.IndexOf(__instance);
                if (index < 0) return true;
                DropLog.Pressed();
                Doors.Pressed(__instance);
                if (plane.IsServer) __instance.ServerCargoDrop();
                else if (plane.HasAuthority)
                {
                    __instance.SpringOpenBayDoors();
                    plane.CmdCargoDrop(weaponStation.Number, (byte)index);
                }
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Drop on first press failed: " + ex);
                return true;
            }
        }
    }
}

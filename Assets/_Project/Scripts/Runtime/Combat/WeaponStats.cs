using TowerStrategy.Citadel;
using UnityEngine;

namespace TowerStrategy.Combat
{
    // How a gun chooses what to shoot (see TurretSystem.Score).
    public enum TargetRole
    {
        Crowd,     // minigun: pours fire into the thickest crowd nobody else is hosing down
        Precise,   // autocannon: one aimed round per bug, picks off stragglers, never doubles up
        Heavy,     // heavy cannon: armoured and tough bugs first, starts focus fire
    }

    // Tuning of one gun. Angles are in degrees, elevation is positive when the barrel looks up.
    public sealed class WeaponDef
    {
        public ModuleType Type;
        public float BaseRange;
        public float Interval;
        public float Damage;
        public float SplashRadius;       // 0 = only the body that was hit
        public float SplashFraction;     // share of Damage dealt to everyone else inside SplashRadius
        public bool Pierce;              // ignores armour
        public TargetRole Role;
        public float Accuracy = 1f;      // expected share of shots that land, for planning who shoots whom
        public float ProjectileSpeed;    // shots fly in a straight line along the barrel
        public float Spread;             // half-angle of the random cone around the barrel axis
        public float YawSpeed, PitchSpeed;
        public float MinElevation, MaxElevation;
        public float AimTolerance;       // fires only when the barrel is this close to the lead point
        public float Recoil;             // how far the barrel kicks back, m
        public float SpinUp;             // seconds to spin the barrel cluster up; 0 = no rotating barrels

        public float TracerLength, TracerWidth;
        public Color TracerColor;
        public float FlashSize, ImpactSize;
    }

    public static class WeaponStats
    {
        public const float RangePerLevel = 3f;
        public const float RepairPerSecond = 4f;
        public const float GroundAimHeight = 0.7f;

        // Lowest elevations keep the muzzle above the platform deck (checked against the rigs in CitadelParts).
        // A wall of lead: huge rate, wide spread, weak bullets. Bullets that miss the aimed bug hit its neighbours,
        // so the thicker the crowd the less is wasted. Armour swallows almost every bullet.
        public static readonly WeaponDef Minigun = new()
        {
            Type = ModuleType.Minigun, Role = TargetRole.Crowd, Accuracy = 0.5f,
            BaseRange = 18f, Interval = 1f / 24f, Damage = 4f,
            ProjectileSpeed = 150f, Spread = 5f, YawSpeed = 260f, PitchSpeed = 180f,
            MinElevation = -60f, MaxElevation = 80f, AimTolerance = 4f, SpinUp = 0.5f,
            TracerLength = 2.6f, TracerWidth = 0.1f, TracerColor = new Color(4f, 2.8f, 1.2f, 1f),
            FlashSize = 0.7f, ImpactSize = 0.5f,
        };

        // One aimed round at a time: no blast, almost no spread, fast shell, reaches further than the minigun.
        // Kills a small bug with one shot, only scratches the heavy one.
        public static readonly WeaponDef Autocannon = new()
        {
            Type = ModuleType.Autocannon, Role = TargetRole.Precise,
            BaseRange = 32f, Interval = 0.5f, Damage = 30f,
            ProjectileSpeed = 140f, Spread = 0.1f, YawSpeed = 160f, PitchSpeed = 110f,
            MinElevation = -38f, MaxElevation = 70f, AimTolerance = 0.4f, Recoil = 0.22f,
            TracerLength = 2.8f, TracerWidth = 0.2f, TracerColor = new Color(4f, 2.2f, 0.8f, 1f),
            FlashSize = 1.1f, ImpactSize = 0.8f,
        };

        // Slow, rare, devastating: pierces armour and the blast hurts everyone around.
        public static readonly WeaponDef HeavyCannon = new()
        {
            Type = ModuleType.HeavyCannon, Role = TargetRole.Heavy,
            BaseRange = 34f, Interval = 2.5f, Damage = 170f,
            SplashRadius = 2.6f, SplashFraction = 0.5f, Pierce = true,
            ProjectileSpeed = 80f, Spread = 0f, YawSpeed = 60f, PitchSpeed = 35f,
            MinElevation = -30f, MaxElevation = 45f, AimTolerance = 0.6f, Recoil = 0.5f,
            TracerLength = 2.4f, TracerWidth = 0.44f, TracerColor = new Color(5f, 3f, 1.4f, 1f),
            FlashSize = 2f, ImpactSize = 2.6f,
        };

        public static WeaponDef Get(ModuleType type) => type switch
        {
            ModuleType.Minigun => Minigun,
            ModuleType.Autocannon => Autocannon,
            ModuleType.HeavyCannon => HeavyCannon,
            _ => null,
        };

        public static float Range(ModuleType type, int height)
        {
            var w = Get(type);
            return w == null ? 0f : w.BaseRange + RangePerLevel * height;
        }

        // Radius around the column (on the ground) that the gun cannot hit: the barrel will not dip any lower,
        // or the shot would run into the edge of its own roof (measured straight out from a side, the worst case).
        public static float DeadZone(ModuleType type, int height)
        {
            var w = Get(type);
            if (w == null)
                return 0f;
            float forward = CitadelParts.PivotOffset(type).z;
            float roofEdge = Mathf.Atan2(CitadelParts.PivotHeight(type), CitadelCover.ColumnHalf - forward) * Mathf.Rad2Deg;
            float dip = Mathf.Min(-w.MinElevation, roofEdge);
            float drop = height * CitadelModel.LevelHeight + CitadelParts.PlatformHeight + CitadelParts.PivotHeight(type) - GroundAimHeight;
            return forward + drop / Mathf.Tan(dip * Mathf.Deg2Rad);
        }
    }
}

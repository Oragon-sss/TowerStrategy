using System;
using System.Collections.Generic;
using TowerStrategy.Citadel;
using TowerStrategy.Enemies;
using UnityEngine;

namespace TowerStrategy.Combat
{
    // Automatic defence. Every finished gun turns its turret (yaw, full circle) and raises or lowers its barrel
    // (pitch, within the gun's limits) towards the lead point of its target, and fires only once the barrel
    // actually points there. The shot leaves the muzzle along the barrel axis and flies straight.
    // A gun only takes targets it has a clear line to: the citadel's own walls, core and guns block shots.
    //
    // Fire is shared out instead of every gun shooting the bug closest to the walls:
    // - every shot books its expected damage on its target; a bug whose booked damage covers its health is as
    //   good as dead and nobody else wastes shots on it;
    // - a bug that the guns already on it will finish quickly is left to them; a tough one they cannot finish
    //   quickly draws more guns (focus fire);
    // - each gun also follows its role: the minigun hoses the thickest crowd nobody else is hosing, the
    //   autocannon picks off bugs one aimed round at a time, the heavy cannon goes for armour and tough bugs.
    public sealed class TurretSystem
    {
        sealed class Turret
        {
            public Structure Owner;   // the tower the gun stands on
            public int Cell;          // its id, so the gun does not block its own shots
            public ModuleRig Rig;
            public WeaponDef Weapon;
            public float Yaw, Elevation;
            public float Cooldown, Retarget;
            public float Spin, SpinAngle;
            public EnemyAgent Target;
            public bool AimSplash;   // aiming at the ground beside a hidden bug, not at the bug
            public AudioSource Shots, Loop;
            public float LastShot = float.MinValue;
            public int Loaded;            // missile launcher: missiles in the tubes
            public float Reload, RadarAngle;
            public int Jammers;           // flyers clinging to this tower right now
            public float Jam = 1f;        // how much slower it fires because of them
            public float JamSpread;       // and how much wider its shots go, degrees
        }

        // A flyer clinging to a tower shakes it and gets in the way: each one makes its gun fire slower and wider.
        public const float JamPerFlyer = 0.75f, JamSpreadPerFlyer = 3f;
        const int MaxJammers = 3;

        // How many flyers are clinging to this tower now (for the HUD).
        public int Jammers(Structure owner)
        {
            foreach (var t in turrets)
                if (t.Owner == owner)
                    return t.Jammers;
            return 0;
        }

        // Aim statistics for tests: how far the launch direction strayed from the barrel and the muzzle from its axis.
        public sealed class AimStats
        {
            public int Shots;
            public float MinElevation = float.MaxValue, MaxElevation = float.MinValue;
            public float MaxLaunchError, MaxAxisOffset;
        }

        const float FocusTime = 1.5f;        // a bug the guns on it kill faster than this needs no more help
        const float CrowdRadius = 3f;        // bugs closer than this count as one crowd
        const float StreamRadius = 4f;       // miniguns keep their streams of fire this far apart
        const float RetargetInterval = 0.3f;
        static readonly Color FlashColor = new(3f, 2.2f, 1f, 1f);
        static readonly Color HealColor = new(0.4f, 2.5f, 1.8f, 0.6f);
        static readonly float[] SplashAngles = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
        const float SpinRate = 1800f;

        readonly List<Turret> turrets = new();
        readonly CitadelCover cover = new();
        readonly ProjectileSystem projectiles;
        readonly MissileSystem missiles;
        readonly FxSystem fx;
        readonly WeaponSounds sounds;
        float clock;

        public readonly Dictionary<ModuleType, AimStats> Stats = new();
        public ProjectileSystem Projectiles => projectiles;
        public MissileSystem Missiles => missiles;
        public CitadelCover Cover => cover;
        public bool WallsBlockShots = true;   // test switch: off lets shots pass through the citadel
        public bool SmartTargeting = true;    // test switch: off = every gun takes the bug closest to the walls

        public TurretSystem(Transform root, CitadelPalette palette, FxSystem fx, WeaponSounds sounds = null)
        {
            this.fx = fx;
            this.sounds = sounds ?? new WeaponSounds();
            projectiles = new ProjectileSystem(root, palette.FxAdditive, fx);
            missiles = new MissileSystem(root, palette, fx);
        }

        public void Add(Structure owner, ModuleRig rig)
        {
            Remove(owner);
            var t = new Turret
            {
                Owner = owner, Cell = owner.Id, Rig = rig, Weapon = WeaponStats.Get(rig.Type), Cooldown = 0.3f,
                Yaw = rig.Yaw != null ? rig.Yaw.localEulerAngles.y : 0f,
            };
            if (t.Weapon != null)
            {
                t.Loaded = t.Weapon.Magazine;
                if (!WeaponSounds.Muted)
                    t.Shots = WeaponSounds.NewSource(rig.Root, false);
                if (!WeaponSounds.Muted && rig.Type == ModuleType.Minigun && sounds.MinigunLoop != null)
                {
                    t.Loop = WeaponSounds.NewSource(rig.Root, true);
                    t.Loop.clip = sounds.MinigunLoop;
                }
            }
            turrets.Add(t);
        }

        public void Remove(Structure owner) => turrets.RemoveAll(t => t.Owner == owner);

        public void Tick(float dt, Fortress fortress, EnemySystem enemies)
        {
            clock += dt;
            if (WallsBlockShots)
                cover.Rebuild(fortress);
            else
                cover.Clear();
            PrepareTargeting(enemies);
            UpdateJamming(enemies);
            foreach (var t in turrets)
            {
                if (t.Rig.Root == null || t.Weapon == null)
                    continue;
                float range = WeaponStats.Range(t.Rig.Type, t.Owner.Levels);
                if (t.Weapon.Role == TargetRole.Swarm)
                    TickLauncher(t, dt, range, enemies);
                else
                    TickGun(t, dt, range, enemies);
                TickLoopSound(t);
            }
            projectiles.Tick(dt, enemies, cover);
            missiles.Tick(dt, enemies, cover);
        }

        void UpdateJamming(EnemySystem enemies)
        {
            foreach (var t in turrets)
                t.Jammers = 0;
            foreach (var e in enemies.Alive)
            {
                if (e.Dead || !e.Kind.Flying || !e.Attacking || e.Target == null)
                    continue;
                foreach (var t in turrets)
                    if (t.Owner == e.Target)
                        t.Jammers++;
            }
            foreach (var t in turrets)
            {
                int n = Mathf.Min(t.Jammers, MaxJammers);
                t.Jam = 1f + JamPerFlyer * n;
                t.JamSpread = JamSpreadPerFlyer * n;
            }
        }

        // ---------- missile launcher (air defence) ----------

        // Reloads one tube at a time, keeps the search radar turning (faster while it tracks a swarm), points the
        // container at the lead point of the densest swarm in the air and fires the next loaded tube once the
        // container looks close enough there; the seeker does the rest.
        void TickLauncher(Turret t, float dt, float range, EnemySystem enemies)
        {
            var w = t.Weapon;
            var rig = t.Rig;
            t.Cooldown -= dt;
            t.Retarget -= dt;
            if (t.Loaded < w.Magazine)
            {
                t.Reload += dt / t.Jam;
                if (t.Reload >= w.ReloadTime)
                {
                    t.Reload = 0f;
                    rig.Loaded[t.Loaded].SetActive(true);
                    t.Loaded++;
                }
            }
            else
                t.Reload = 0f;

            Vector3 pivot = rig.Pitch.position;
            Vector3 aim = default;
            bool tracking = t.Target != null && LauncherSolve(t, pivot, range, t.Target, out aim);
            if (!tracking || t.Retarget <= 0f)
            {
                t.Target = PickSwarm(t, pivot, range, enemies, out aim);
                t.Retarget = 0.4f;
                tracking = t.Target != null;
            }
            if (rig.Radar != null)
            {
                t.RadarAngle = Mathf.Repeat(t.RadarAngle + (tracking ? 300f : 110f) * dt, 360f);
                rig.Radar.localRotation = Quaternion.Euler(0f, t.RadarAngle, 0f);
            }

            float wantYaw = t.Yaw, wantElevation = 25f;   // at rest the container stays raised, ready to fire
            if (tracking)
                AimAngles(rig, aim, out wantYaw, out wantElevation);
            t.Yaw = Mathf.MoveTowardsAngle(t.Yaw, wantYaw, w.YawSpeed * dt);
            t.Elevation = Mathf.MoveTowards(t.Elevation, Mathf.Clamp(wantElevation, w.MinElevation, w.MaxElevation), w.PitchSpeed * dt);
            rig.Yaw.localRotation = Quaternion.Euler(0f, t.Yaw, 0f);
            rig.Pitch.localRotation = Quaternion.Euler(-t.Elevation, 0f, 0f);
            pivot = rig.Pitch.position;

            bool ready = tracking && t.Loaded > 0 && t.Cooldown <= 0f && Vector3.Angle(rig.Pitch.forward, aim - pivot) <= w.AimTolerance;
            if (!ready)
            {
                t.Cooldown = Mathf.Max(t.Cooldown, 0f);
                return;
            }
            t.Cooldown = w.Interval * t.Jam;
            LaunchMissile(t, enemies);
        }

        void LaunchMissile(Turret t, EnemySystem enemies)
        {
            var w = t.Weapon;
            var rig = t.Rig;
            int k = t.Loaded - 1;
            Transform tube = rig.Tubes[k];
            Vector3 dir = tube.forward;   // parallel to the container axis: it leaves where the launcher points
            missiles.Launch(w, tube.position, dir, t.Target, t.Cell, enemies, SmartTargeting);
            rig.Loaded[k].SetActive(false);
            t.Loaded--;
            t.LastShot = clock;
            fx.Burst(tube.position, FlashColor, w.FlashSize * 0.3f, w.FlashSize, 0.1f, true);
            fx.Burst(tube.position - dir * 1.9f, new Color(0.8f, 0.76f, 0.72f, 0.5f), 0.4f, 2.2f, 0.7f, false);   // back-blast
            var takes = sounds.Shots(w.Type);
            if (takes.Length > 0 && t.Shots != null)
                t.Shots.PlayOneShot(takes[UnityEngine.Random.Range(0, takes.Length)], WeaponSounds.Volume(w.Type));

            if (!Stats.TryGetValue(w.Type, out var s))
                Stats[w.Type] = s = new AimStats();
            s.Shots++;
            s.MinElevation = Mathf.Min(s.MinElevation, t.Elevation);
            s.MaxElevation = Mathf.Max(s.MaxElevation, t.Elevation);
            s.MaxLaunchError = Mathf.Max(s.MaxLaunchError, Vector3.Angle(dir, rig.Pitch.forward));
        }

        // Lead point for the launcher (the missile's average speed over the flight), if the flyer is in the air,
        // in range, inside the container's elevation limits and not hidden behind the citadel.
        bool LauncherSolve(Turret t, Vector3 pivot, float range, EnemyAgent e, out Vector3 aim)
        {
            aim = e.AimPoint;
            if (!MissileSystem.Airborne(e) || Doomed(e) || Flat(aim - t.Rig.Yaw.position).sqrMagnitude > range * range)
                return false;
            var w = t.Weapon;
            float speed = (w.LaunchSpeed + w.ProjectileSpeed) * 0.5f;
            for (int i = 0; i < 3; i++)
                aim = e.AimPoint + e.Velocity * ((aim - pivot).magnitude / speed);
            AimAngles(t.Rig, aim, out float heading, out float elevation);
            if (elevation < w.MinElevation || elevation > w.MaxElevation)
                return false;
            return !cover.Blocked(PivotAt(t.Rig, heading), aim, t.Cell);
        }

        // The flyer at the heart of the densest swarm in the air (most other flyers within the blast), closer to
        // the citadel breaking ties; swarms already covered by missiles in flight count as doomed and are skipped.
        EnemyAgent PickSwarm(Turret t, Vector3 pivot, float range, EnemySystem enemies, out Vector3 aim)
        {
            aim = default;
            EnemyAgent best = null;
            float bestScore = float.MaxValue;
            float r2 = t.Weapon.SplashRadius * t.Weapon.SplashRadius;
            foreach (var e in enemies.Alive)
            {
                if (!MissileSystem.Airborne(e) || Doomed(e))
                    continue;
                int swarm = 0;
                foreach (var o in enemies.Alive)
                    if (o != e && MissileSystem.Airborne(o) && (o.AimPoint - e.AimPoint).sqrMagnitude <= r2 && !Doomed(o))
                        swarm++;
                float score = -12f * swarm + 0.5f * e.CitadelDistance - (t.Target == e ? 5f : 0f);
                if (score >= bestScore || !LauncherSolve(t, pivot, range, e, out var a))
                    continue;
                best = e;
                bestScore = score;
                aim = a;
            }
            return best;
        }

        // Crowd sizes and how much fire every bug already draws, from the guns' current targets.
        void PrepareTargeting(EnemySystem enemies)
        {
            var alive = enemies.Alive;
            foreach (var e in alive)
            {
                e.Crowd = 0;
                e.Assigned = 0f;
            }
            if (!SmartTargeting)
                return;
            const float r2 = CrowdRadius * CrowdRadius;
            for (int i = 0; i < alive.Count; i++)
            {
                var a = alive[i];
                if (a.Dead)
                    continue;
                for (int j = i + 1; j < alive.Count; j++)
                {
                    var b = alive[j];
                    float dx = a.Position.x - b.Position.x;
                    if (dx * dx > r2 || b.Dead)
                        continue;
                    float dz = a.Position.z - b.Position.z;
                    if (dx * dx + dz * dz > r2)
                        continue;
                    a.Crowd++;
                    b.Crowd++;
                }
            }
            foreach (var t in turrets)   // missiles book their damage themselves (MissileSystem.Launch)
                if (t.Weapon != null && t.Weapon.Role != TargetRole.Swarm && t.Target != null && !t.Target.Dead)
                    t.Target.Assigned += Dps(t.Weapon, t.Target);
        }

        void TickGun(Turret t, float dt, float range, EnemySystem enemies)
        {
            var w = t.Weapon;
            var rig = t.Rig;
            Vector3 pivot = rig.Pitch.position;
            t.Cooldown -= dt;
            t.Retarget -= dt;

            Vector3 aim = default;
            bool splash = false;
            bool tracking = t.Target != null && !Doomed(t.Target) && Solve(t, pivot, range, t.Target, out aim, out splash);
            if (!tracking || t.Retarget <= 0f)
            {
                var old = t.Target;
                t.Target = PickTarget(t, pivot, range, enemies, out aim, out splash);
                t.Retarget = SmartTargeting ? RetargetInterval : 0.75f;
                tracking = t.Target != null;
                // Book the switch at once so the next gun this tick already sees it.
                if (SmartTargeting && old != t.Target)
                {
                    if (old != null)
                        old.Assigned -= Dps(w, old);
                    if (t.Target != null)
                        t.Target.Assigned += Dps(w, t.Target);
                }
            }
            t.AimSplash = splash;

            // Turn and raise the barrel; with nothing to shoot it slowly levels out.
            float wantYaw = t.Yaw, wantElevation = 0f, pitchSpeed = w.PitchSpeed * 0.35f;
            if (tracking)
            {
                AimAngles(rig, aim, out wantYaw, out wantElevation);
                pitchSpeed = w.PitchSpeed;
            }
            t.Yaw = Mathf.MoveTowardsAngle(t.Yaw, wantYaw, w.YawSpeed * dt);
            t.Elevation = Mathf.MoveTowards(t.Elevation, Mathf.Clamp(wantElevation, w.MinElevation, w.MaxElevation), pitchSpeed * dt);
            rig.Yaw.localRotation = Quaternion.Euler(0f, t.Yaw, 0f);
            rig.Pitch.localRotation = Quaternion.Euler(-t.Elevation, 0f, 0f);
            pivot = rig.Pitch.position;   // the trunnions moved with the turn

            if (w.SpinUp > 0f)
            {
                t.Spin = Mathf.MoveTowards(t.Spin, tracking ? 1f : 0f, dt / w.SpinUp);
                t.SpinAngle = Mathf.Repeat(t.SpinAngle + SpinRate * t.Spin * dt, 360f);
                foreach (var s in rig.Spinners)
                    s.localRotation = Quaternion.Euler(0f, 0f, t.SpinAngle);
            }
            if (rig.Barrel != null)
                rig.Barrel.localPosition = Vector3.MoveTowards(rig.Barrel.localPosition, rig.BarrelRest, w.Recoil / Mathf.Min(w.Interval * 0.75f, 1f) * dt);

            bool ready = tracking && t.Cooldown <= 0f && t.Spin >= (w.SpinUp > 0f ? 0.9f : 0f)
                         && Vector3.Angle(rig.Pitch.forward, aim - pivot) <= w.AimTolerance;
            if (!ready)
            {
                t.Cooldown = Mathf.Max(t.Cooldown, 0f);
                return;
            }
            do
            {
                Fire(t, pivot, range);
                t.Cooldown += w.Interval * t.Jam;
            } while (t.Cooldown <= 0f);
        }

        static float PerHit(WeaponDef w, EnemyAgent e) => w.Pierce ? w.Damage : Mathf.Max(1f, w.Damage - e.Kind.Armor);
        static float Dps(WeaponDef w, EnemyAgent e) => PerHit(w, e) * w.Accuracy / w.Interval;

        // Shots already on their way will kill it.
        bool Doomed(EnemyAgent e) => SmartTargeting && e.Health - e.Incoming <= 0f;

        // How much this gun wants this bug; lower is better. Danger comes first (how close the bug is to the
        // walls, in metres), the rest shifts it by the equivalent of some metres.
        float Score(Turret t, EnemyAgent e)
        {
            var w = t.Weapon;
            if (w.Role == TargetRole.Heavy && e.Kind.Flying)
                return float.MaxValue;   // far too slow to follow a flyer
            if (!SmartTargeting)
                return e.CitadelDistance - (w.Role == TargetRole.Heavy && e.Kind.Armor > 0f ? 1000f : 0f);
            float remaining = e.Health - e.Incoming;
            if (remaining <= 0f)
                return float.MaxValue;

            float score = e.CitadelDistance * (w.Role == TargetRole.Precise ? 0.5f : 1f);
            float own = Dps(w, e);
            float others = e.Assigned - (t.Target == e ? own : 0f);
            if (others > 0f)
                score += remaining / others <= FocusTime ? 40f : -10f;   // they finish it without me / it needs everyone
            if (PerHit(w, e) < w.Damage * 0.5f)
                score += 25f;                                            // armour swallows most of this gun's damage
            int crowd = Mathf.Min(e.Crowd, 8);
            switch (w.Role)
            {
                case TargetRole.Crowd:
                    score -= 1.5f * crowd;
                    if (InOtherStream(t, e))
                        score += 30f;
                    break;
                case TargetRole.Precise:
                    if (crowd <= 1)
                        score -= 6f;   // stragglers are its job
                    if (e.Kind.Speed > 4f)
                        score -= 3f;   // fast bugs dodge the minigun's spray
                    break;
                case TargetRole.Heavy:
                    score -= e.Kind.Armor > 0f ? 50f + e.Kind.MaxHealth / 100f : crowd;
                    break;
            }
            if (t.Target == e)
                score -= 5f;           // do not flick between equal targets
            return score;
        }

        // Another minigun is already pouring fire into this spot.
        bool InOtherStream(Turret t, EnemyAgent e)
        {
            foreach (var o in turrets)
                if (o != t && o.Weapon != null && o.Weapon.Role == TargetRole.Crowd && o.Target != null && !o.Target.Dead
                    && (o.Target.Position - e.Position).sqrMagnitude < StreamRadius * StreamRadius)
                    return true;
            return false;
        }

        // Lead point of a straight shot at this enemy, or false if it is out of range, out of the barrel's reach or
        // hidden behind the citadel. The gun tries the middle of the body, then the top of its back; a gun with
        // explosive shells that sees neither aims at open ground next to the bug, close enough for the blast.
        bool Solve(Turret t, Vector3 pivot, float range, EnemyAgent e, out Vector3 aim, out bool splash)
        {
            aim = e.AimPoint;
            splash = false;
            if (e.Dead || Flat(aim - t.Rig.Yaw.position).sqrMagnitude > range * range)
                return false;
            float height = e.Kind.AimHeight;
            if (TryPoint(t, pivot, e, e.Up * height, out aim) ||
                TryPoint(t, pivot, e, e.Up * (height + e.Kind.Radius * 0.6f), out aim))
                return true;

            var w = t.Weapon;
            if (w.SplashRadius <= 0f || e.Position.y > 0.5f)   // no ground to burst on next to a flyer
                return false;
            float reach = (w.SplashRadius + e.Kind.Radius * 0.5f) * 0.8f;
            float flat = reach * reach - height * height;
            if (flat <= 0.01f)
                return false;
            flat = Mathf.Sqrt(flat);
            float outward = Mathf.Atan2(e.Position.x, e.Position.z) * Mathf.Rad2Deg;
            splash = true;
            foreach (float a in SplashAngles)
                if (TryPoint(t, pivot, e, Quaternion.Euler(0f, outward + a, 0f) * Vector3.forward * flat + Vector3.up * 0.05f, out aim))
                    return true;
            splash = false;
            return false;
        }

        // Lead point for a spot that moves with the enemy (offset from its feet), if the barrel can reach it and
        // nothing of the citadel stands between the gun and that spot.
        bool TryPoint(Turret t, Vector3 pivot, EnemyAgent e, Vector3 offset, out Vector3 aim)
        {
            Vector3 point = e.Position + offset;
            aim = point;
            for (int i = 0; i < 3; i++)
            {
                float time = Mathf.Max((aim - pivot).magnitude - t.Rig.MuzzleDistance, 0f) / t.Weapon.ProjectileSpeed;
                aim = point + e.Velocity * time;
            }
            AimAngles(t.Rig, aim, out float heading, out float elevation);
            if (elevation < t.Weapon.MinElevation || elevation > t.Weapon.MaxElevation)
                return false;
            return !cover.Blocked(PivotAt(t.Rig, heading), aim, t.Cell);
        }

        // Where the trunnions will be once the turret has turned to `heading`.
        static Vector3 PivotAt(ModuleRig rig, float heading)
        {
            Vector3 p = rig.Yaw.position;
            p.y = rig.Pitch.position.y;
            return p + Quaternion.Euler(0f, heading, 0f) * Vector3.forward * rig.PivotForward;
        }

        EnemyAgent PickTarget(Turret t, Vector3 pivot, float range, EnemySystem enemies, out Vector3 aim, out bool splash)
        {
            EnemyAgent best = null;
            aim = default;
            splash = false;
            float bestScore = float.MaxValue;
            foreach (var e in enemies.Alive)
            {
                if (e.Dead)
                    continue;
                float score = Score(t, e);
                if (score >= bestScore || !Solve(t, pivot, range, e, out var a, out bool s))
                    continue;
                best = e;
                bestScore = score;
                aim = a;
                splash = s;
            }
            return best;
        }

        void Fire(Turret t, Vector3 pivot, float range)
        {
            var w = t.Weapon;
            var rig = t.Rig;
            Vector3 muzzle = rig.Muzzle.position;
            Vector3 axis = rig.Muzzle.forward;
            Vector3 dir = axis;
            float spread = w.Spread + t.JamSpread;
            if (spread > 0f)
            {
                Vector2 r = UnityEngine.Random.insideUnitCircle * Mathf.Tan(spread * Mathf.Deg2Rad);
                dir = (axis + rig.Muzzle.right * r.x + rig.Muzzle.up * r.y).normalized;
            }
            float expected = 0f;
            if (SmartTargeting && t.Target != null)
                expected = PerHit(w, t.Target) * (t.AimSplash ? w.SplashFraction : w.Accuracy);
            projectiles.Launch(w, muzzle, dir, range * 1.3f + rig.MuzzleDistance, t.Cell, SmartTargeting ? t.Target : null, expected);
            t.LastShot = clock;
            var takes = sounds.Shots(w.Type);
            if (takes.Length > 0 && t.Shots != null)
            {
                t.Shots.pitch = UnityEngine.Random.Range(0.94f, 1.06f);
                t.Shots.PlayOneShot(takes[UnityEngine.Random.Range(0, takes.Length)], WeaponSounds.Volume(w.Type));
            }
            fx.Burst(muzzle, FlashColor, w.FlashSize * 0.35f, w.FlashSize, 0.07f, true);
            fx.Tracer(muzzle, muzzle + axis * w.FlashSize * 1.4f, FlashColor, w.FlashSize * 0.3f, 0.05f);
            if (rig.Barrel != null)
                rig.Barrel.localPosition = rig.BarrelRest - Vector3.forward * w.Recoil;

            if (!Stats.TryGetValue(w.Type, out var s))
                Stats[w.Type] = s = new AimStats();
            s.Shots++;
            s.MinElevation = Mathf.Min(s.MinElevation, t.Elevation);
            s.MaxElevation = Mathf.Max(s.MaxElevation, t.Elevation);
            s.MaxLaunchError = Mathf.Max(s.MaxLaunchError, Vector3.Angle(dir, rig.Pitch.forward) - spread);
            s.MaxAxisOffset = Mathf.Max(s.MaxAxisOffset, Vector3.Cross(muzzle - pivot, rig.Pitch.forward).magnitude);
        }

        // The minigun's burst loops while bullets keep coming and ends with the tail recording when they stop.
        void TickLoopSound(Turret t)
        {
            if (t.Loop == null)
                return;
            bool firing = clock - t.LastShot < 0.15f;
            if (firing && !t.Loop.isPlaying)
            {
                t.Loop.volume = WeaponSounds.MinigunVolume;
                t.Loop.time = UnityEngine.Random.Range(0f, t.Loop.clip.length * 0.9f);   // miniguns side by side do not play in unison
                t.Loop.Play();
            }
            else if (!firing && t.Loop.isPlaying)
            {
                t.Loop.Stop();
                if (sounds.MinigunStop != null)
                    t.Shots.PlayOneShot(sounds.MinigunStop, WeaponSounds.MinigunVolume);
            }
        }

        // For tests: why each gun can or cannot shoot this enemy (R out of range, E barrel cannot reach the body,
        // B body hidden, S only the blast next to it, + direct shot).
        public string Explain(EnemyAgent e)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var t in turrets)
            {
                if (t.Weapon == null || t.Rig.Root == null)
                    continue;
                float range = WeaponStats.Range(t.Rig.Type, t.Owner.Levels);
                Vector3 pivot = t.Rig.Pitch.position;
                char code;
                if (t.Weapon.AirOnly)
                    code = !MissileSystem.Airborne(e) ? '-' : LauncherSolve(t, pivot, range, e, out _) ? '+' : 'R';
                else if (Flat(e.AimPoint - t.Rig.Yaw.position).sqrMagnitude > range * range)
                    code = 'R';
                else if (TryPoint(t, pivot, e, e.Up * e.Kind.AimHeight, out _) ||
                         TryPoint(t, pivot, e, e.Up * (e.Kind.AimHeight + e.Kind.Radius * 0.6f), out _))
                    code = '+';
                else if (Solve(t, pivot, range, e, out _, out _))
                    code = 'S';
                else
                {
                    AimAngles(t.Rig, e.AimPoint, out _, out float elevation);
                    code = elevation < t.Weapon.MinElevation || elevation > t.Weapon.MaxElevation ? 'E' : 'B';
                }
                sb.Append($"{t.Rig.Type.ToString()[0]}{t.Owner.Id}:{code} ");
            }
            return sb.ToString();
        }

        // Turret heading and barrel elevation that put the bore axis through `aim`. The trunnions sit PivotForward
        // in front of the turning axis, always in the vertical plane of the heading, so the heading is measured
        // from the turning axis and the elevation from where the trunnions will be once turned.
        public static void AimAngles(ModuleRig rig, Vector3 aim, out float heading, out float elevation)
        {
            Vector3 d = aim - rig.Yaw.position;
            heading = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float flat = Mathf.Max(Flat(d).magnitude - rig.PivotForward, 0.01f);
            elevation = Mathf.Atan2(aim.y - rig.Pitch.position.y, flat) * Mathf.Rad2Deg;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        public void HealVisual(Vector3 corePosition) => fx.Burst(corePosition, HealColor, 1f, 3f, 0.6f, true);
    }
}

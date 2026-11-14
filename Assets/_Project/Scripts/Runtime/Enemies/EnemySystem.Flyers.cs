using System;
using TowerStrategy.Citadel;
using UnityEngine;

namespace TowerStrategy.Enemies
{
    // Where a flyer holds on to its target once it has landed.
    public struct Landing
    {
        public Structure Target;
        public Vector3 Contact;        // the claws: on the face of the structure, or on the ground in front of it
        public Vector3 Normal;         // outward normal of that face (horizontal)
        public bool OnWall;            // clings to the face; otherwise stands on the ground facing it
        public Quaternion Rotation;    // of the root once it has latched on
    }

    // Flyers: cruise over everything towards the nearest structure, dive at it with the claws thrust forward,
    // latch on and gnaw. A tall structure (tower, keep, module) is attacked hanging on its side; a wall is too low
    // to hang on, so the flyer lands on the ground in front of it. If the target falls, the flyer takes off again.
    //
    // The clips were made for this placement of the root (see _Source/FlyBug/build_fly_bug.py):
    //   Fly, DiveAttack  - upright, turned only around the vertical; the nose-down tilt of the dive is in the clip;
    //   DiveLatch        - starts in the dive pose; until the claws touch (frame 8) the root is carried onto the
    //                      surface and turned from upright to lying on it;
    //   AttackGround/Wall- the surface is the root's ground plane (on a wall: up = out of the wall, forward = up it);
    //   TakeOffGround/Wall- start in the attack pose; the root stays put for the push-off (frame 9), then is carried
    //                      away and turned upright, facing the surface it left. The clip ends on Fly's first frame.
    public sealed partial class EnemySystem
    {
        const float LatchTouch = 8f / 30f;      // DiveLatch: the claws touch the surface on this frame
        const float LatchLength = 27f / 30f;
        const float LatchBlend = 0.1f;
        const float LatchLead = 0.5f;           // the dive ends this far (model units) short of the contact point
        const float GroundReach = 0.28f;        // a flyer on the ground stands this far (model units) from the face
        const float FaceInset = 0.12f;          // storey panels stand a little inside the footprint
        const float DiveAngle = 32f;            // below the horizon
        const float ClimbRate = 3f;
        const float TakeOffTime = 24f / 30f;
        const float TakeOffPush = 9f / 30f;     // the claws let go here
        const float TakeOffFade = 0.2f;         // into Fly, before the one-shot clip runs out
        const float WingClearance = 0.33f;      // half the span (model units) of the wings folded on a wall
        const float CrowdPenalty = 5f;          // metres a target seems further for each flyer already on it
        public static float GunLure = 30f;      // a harasser counts a tower with a gun as this many metres nearer
        static readonly Vector3[] Faces = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };

        void TickFlyer(int i, float dt, Fortress fortress, Action<Structure, float> damage, bool frozen)
        {
            var e = Alive[i];
            Vector3 before = e.Position;
            e.Attacking = false;
            if (!frozen)
            {
                e.StateTime += dt;
                switch (e.Flight)
                {
                    case FlightState.Cruise: Cruise(e, i, dt, fortress); break;
                    case FlightState.Dive: Dive(e, dt); break;
                    case FlightState.Latch: Latch(e, damage); break;
                    case FlightState.Attack: Gnaw(e, dt, damage); break;
                    case FlightState.TakeOff: TakeOff(e, dt); break;
                }
            }

            e.Target = e.Flight == FlightState.Attack ? e.Landing.Target : null;
            e.Up = e.Rotation * Vector3.up;
            e.Velocity = dt > 0f ? Vector3.Lerp(e.Velocity, (e.Position - before) / dt, 1f - Mathf.Exp(-10f * dt)) : Vector3.zero;
            e.CitadelDistance = e.Flight switch
            {
                FlightState.Cruise or FlightState.Dive => e.Landing.Target != null ? (e.Landing.Contact - e.Position).magnitude : 999f,
                FlightState.TakeOff => 20f,
                _ => 0f,
            };

            var t = e.GameObject.transform;
            t.SetPositionAndRotation(e.Position, e.Rotation);
            if (e.Animator == null)
                return;
            string want = e.Flight switch
            {
                FlightState.Dive => FlyerStates.Dive,
                FlightState.Latch => FlyerStates.Latch,
                FlightState.Attack => e.Landing.OnWall ? FlyerStates.AttackWall : FlyerStates.AttackGround,
                FlightState.TakeOff when e.StateTime < TakeOffTime - TakeOffFade =>
                    e.Landing.OnWall ? FlyerStates.TakeOffWall : FlyerStates.TakeOffGround,
                _ => FlyerStates.Fly,
            };
            if (want != e.State)
            {
                bool fromTakeOff = e.State == FlyerStates.TakeOffGround || e.State == FlyerStates.TakeOffWall;
                float fade = want switch
                {
                    FlyerStates.Dive => 0.2f,
                    FlyerStates.Latch => 0.06f,
                    FlyerStates.Fly => fromTakeOff ? TakeOffFade : 0.25f,
                    FlyerStates.TakeOffGround or FlyerStates.TakeOffWall => 0.12f,
                    _ => LatchBlend,
                };
                // Out of a take-off, Fly picks up at the same phase: the take-off clip runs on into Fly's first frame.
                float offset = want == FlyerStates.Fly && fromTakeOff && e.Flight == FlightState.TakeOff ? e.StateTime : 0f;
                e.Animator.CrossFadeInFixedTime(want, fade, 0, offset);
                e.State = want;
            }
            if (!Application.isPlaying)
                e.Animator.Update(dt);
        }

        void SetFlight(EnemyAgent e, FlightState state)
        {
            e.Flight = state;
            e.StateTime = 0f;
        }

        static bool Standing(Structure s) => s != null && s.Built && !s.Destroyed;

        void Cruise(EnemyAgent e, int index, float dt, Fortress fortress)
        {
            if (!Standing(e.Landing.Target))
                e.Landing = PlanLanding(e, fortress, PickTarget(e, fortress));
            Vector3 heading = e.Facing;
            if (e.Landing.Target != null)
            {
                Vector3 to = e.Landing.Contact - e.Position;
                Vector3 flat = new(to.x, 0f, to.z);
                float drop = e.Position.y - e.Landing.Contact.y;
                float run = Mathf.Max(drop, 0.5f) / Mathf.Tan(DiveAngle * Mathf.Deg2Rad) + LatchLead * e.Scale;
                if (flat.magnitude <= run && drop > 1f)
                {
                    StartDive(e, fortress);
                    return;
                }
                if (flat.sqrMagnitude > 1e-4f)
                    heading = flat.normalized;
            }
            e.Position += e.Facing * (e.Kind.Speed * dt);
            e.Position.y = Mathf.MoveTowards(e.Position.y, e.Altitude, ClimbRate * dt);
            e.Facing = Vector3.RotateTowards(e.Facing, heading, Mathf.PI * dt, 0f);
            e.Facing.y = 0f;
            e.Facing.Normalize();

            // Flyers in the air keep a little apart from each other.
            for (int j = 0; j < Alive.Count; j++)
            {
                var o = Alive[j];
                if (j == index || !o.Kind.Flying || o.Flight != FlightState.Cruise)
                    continue;
                Vector3 d = e.Position - o.Position;
                float min = (e.Kind.Radius + o.Kind.Radius) * 1.1f;
                float sq = d.sqrMagnitude;
                if (sq >= min * min || sq < 1e-6f)
                    continue;
                float dist = Mathf.Sqrt(sq);
                e.Position += d / dist * Mathf.Min((min - dist) * 0.5f, 3f * dt);
            }
            float bank = Vector3.SignedAngle(e.Facing, heading, Vector3.up);
            e.Rotation = Quaternion.LookRotation(e.Facing) * Quaternion.Euler(0f, 0f, -Mathf.Clamp(bank * 0.5f, -25f, 25f));
        }

        void StartDive(EnemyAgent e, Fortress fortress)
        {
            e.Landing = PlanLanding(e, fortress, e.Landing.Target);   // the face that looks at it from here
            Vector3 dir = (e.Landing.Contact - e.Position).normalized;
            e.LatchFrom = e.Landing.Contact - dir * (LatchLead * e.Scale);
            SetFlight(e, FlightState.Dive);
        }

        void Dive(EnemyAgent e, float dt)
        {
            if (!Standing(e.Landing.Target))
            {
                StartTakeOff(e);
                return;
            }
            Vector3 to = e.LatchFrom - e.Position;
            float step = e.Kind.DiveSpeed * dt;
            Vector3 flat = new(to.x, 0f, to.z);
            if (flat.sqrMagnitude > 1e-4f)
                e.Facing = flat.normalized;
            e.Rotation = Quaternion.LookRotation(e.Facing);
            if (to.magnitude > step)
            {
                e.Position += to.normalized * step;
                return;
            }
            e.Position = e.LatchFrom;
            e.LatchFromRotation = e.Rotation;
            SetFlight(e, FlightState.Latch);
        }

        void Latch(EnemyAgent e, Action<Structure, float> damage)
        {
            var l = e.Landing;
            if (!Standing(l.Target))
            {
                StartTakeOff(e);
                return;
            }
            float k = Mathf.Clamp01(e.StateTime / LatchTouch);
            e.Position = Vector3.Lerp(e.LatchFrom, l.Contact, 1f - (1f - k) * (1f - k));
            e.Rotation = Quaternion.Slerp(e.LatchFromRotation, l.Rotation, k * k * (3f - 2f * k));
            if (k >= 1f && e.AttackTimer >= 0f)
            {
                damage(l.Target, e.Kind.Damage);   // the claws of the dive strike first
                e.AttackTimer = -1f;
            }
            if (e.StateTime >= LatchLength - LatchBlend)
            {
                e.AttackTimer = 0f;
                SetFlight(e, FlightState.Attack);
            }
        }

        void Gnaw(EnemyAgent e, float dt, Action<Structure, float> damage)
        {
            var l = e.Landing;
            if (!Standing(l.Target) || (l.OnWall && l.Contact.y > l.Target.Top))
            {
                StartTakeOff(e);
                return;
            }
            e.Position = l.Contact;
            e.Rotation = l.Rotation;
            e.Target = l.Target;
            e.Attacking = true;
            Bite(e, dt, damage);
        }

        void StartTakeOff(EnemyAgent e)
        {
            if (e.Flight == FlightState.Cruise || e.Flight == FlightState.Dive)
            {
                e.Landing = default;
                SetFlight(e, FlightState.Cruise);
                return;
            }
            e.Altitude = e.Kind.CruiseHeight + UnityEngine.Random.Range(0f, 3f);
            e.LatchFromRotation = e.Rotation;
            SetFlight(e, FlightState.TakeOff);
        }

        // The clip crouches and pushes off while the root stays on the surface; then the flyer springs up and away
        // from the face it held on to, levelling out to face it (on a wall that is a quarter turn back from it,
        // nose down from pointing up the wall); then it is off to a new target.
        void TakeOff(EnemyAgent e, float dt)
        {
            Vector3 away = e.Landing.Normal;
            if (away.sqrMagnitude > 0.5f)
                e.Facing = -away;
            float k = Mathf.Clamp01((e.StateTime - TakeOffPush) / (TakeOffTime - TakeOffPush));
            if (e.StateTime > TakeOffPush)
                e.Position += (away * 3f + Vector3.up * 5f) * (Mathf.Min(1f, k * 2.5f) * dt);
            e.Rotation = Quaternion.Slerp(e.LatchFromRotation, Quaternion.LookRotation(e.Facing), k * k * (3f - 2f * k));
            if (e.StateTime < TakeOffTime)
                return;
            e.Landing = default;
            SetFlight(e, FlightState.Cruise);
        }

        // The nearest finished structure, give or take a few metres, so a swarm spreads over the nearest few.
        // A harasser counts a tower with a gun as much nearer: guns are what it is after.
        Structure PickTarget(EnemyAgent e, Fortress fortress)
        {
            Structure best = null;
            float bestScore = float.MaxValue;
            foreach (var s in fortress.Structures)
            {
                if (!Standing(s))
                    continue;
                Vector3 c = s.Center;
                float dx = Mathf.Max(Mathf.Abs(e.Position.x - c.x) - s.SizeX * 0.5f, 0f);
                float dz = Mathf.Max(Mathf.Abs(e.Position.z - c.z) - s.SizeZ * 0.5f, 0f);
                float score = Mathf.Sqrt(dx * dx + dz * dz) + UnityEngine.Random.value * 6f;
                if (e.Kind.Role == EnemyRole.Harasser && s.Kind == StructureKind.Tower && s.GunBuilt)
                    score -= GunLure;
                // A swarm spreads out: every flyer already heading for this one or holding on to it makes it less inviting.
                foreach (var o in Alive)
                    if (o != e && o.Kind.Flying && !o.Dead && o.Landing.Target == s)
                        score += CrowdPenalty;
                if (score < bestScore)
                {
                    best = s;
                    bestScore = score;
                }
            }
            return best;
        }

        // A free spot on a face of the structure that looks towards the flyer: not covered by a neighbour, clear of
        // the corners (the folded wings stick out) and as far as it can get from where other flyers hold on.
        Landing PlanLanding(EnemyAgent e, Fortress fortress, Structure s)
        {
            var best = new Landing { Target = s, Rotation = Quaternion.identity };
            if (s == null)
                return best;
            Vector3 c = s.Center;
            float hx = s.SizeX * 0.5f, hz = s.SizeZ * 0.5f;
            Vector3 d = e.Position - c;
            d.y = 0f;
            Vector3 dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward;
            float bestScore = float.MinValue;
            Vector3 fallback = Vector3.forward;
            foreach (var n in Faces)
            {
                float facing = Vector3.Dot(dir, n);
                if (facing > Vector3.Dot(dir, fallback))
                    fallback = n;
                float depth = n.x != 0f ? hx : hz, half = n.x != 0f ? hz : hx;
                if (facing < -0.2f || fortress.SolidAt(c + n * (depth + 0.5f)) != null)
                    continue;
                Vector3 along = Vector3.Cross(Vector3.up, n);
                float margin = Mathf.Min(WingClearance * e.Scale, half);
                for (int k = 0; k < 6; k++)
                {
                    var spot = MakeLanding(e, fortress, s, n, c + n * depth + along * UnityEngine.Random.Range(margin - half, half - margin));
                    float score = Mathf.Min(Room(e, spot.Contact), 3f) - (1f - facing) * 1.5f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = spot;
                    }
                }
            }
            if (bestScore == float.MinValue)   // every face is covered: hold on to the one that looks at it anyway
                best = MakeLanding(e, fortress, s, fallback, c + fallback * (fallback.x != 0f ? hx : hz));
            return best;
        }

        // How far this spot is from where the other flyers hold on or are heading.
        float Room(EnemyAgent e, Vector3 spot)
        {
            float room = 99f;
            foreach (var o in Alive)
                if (o != e && o.Kind.Flying && !o.Dead && o.Landing.Target != null)
                    room = Mathf.Min(room, (o.Landing.Contact - spot).magnitude);
            return room;
        }

        // A tall structure is held on its face; a wall is too low for that, so the flyer stands on the ground in
        // front of it (unless something is built there).
        static Landing MakeLanding(EnemyAgent e, Fortress fortress, Structure s, Vector3 n, Vector3 face)
        {
            var l = new Landing { Target = s, Normal = n };
            Vector3 ground = face + n * (GroundReach * e.Scale);
            l.OnWall = s.Kind != StructureKind.Wall || fortress.SolidAt(ground) != null;
            if (l.OnWall)
            {
                float top = s.Kind == StructureKind.Wall ? Fortress.WallHeight : s.Top;
                float low = 1f, high = Mathf.Max(low, top - 0.3f - 0.3f * e.Scale);   // the head stays below the roof edge
                l.Contact = face - n * FaceInset + Vector3.up * UnityEngine.Random.Range(low, high);
                l.Rotation = Quaternion.LookRotation(Vector3.up, n);
            }
            else
            {
                l.Contact = ground;
                l.Rotation = Quaternion.LookRotation(-n, Vector3.up);
            }
            return l;
        }
    }
}

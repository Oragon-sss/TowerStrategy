using System;
using System.Collections.Generic;
using TowerStrategy.Combat;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    // The fortress's drones.
    // Repair drones live in repair bays (two per bay): each flies to the most damaged finished structure nobody
    // else is mending, hovers over it and restores its health, then looks for the next one.
    // Build drones are the visible side of the build queue: one per job being built right now, flying out from
    // a workshop (or from the keep while there is no workshop) and hovering over the hologram.
    public sealed class DroneSystem
    {
        sealed class Drone
        {
            public Structure Home;
            public bool Builder;
            public Transform Body;
            public Vector3 Position;
            public Structure Target;
            public float Phase;
        }

        public const int DronesPerBay = 2;
        public const float RepairPerSecond = 30f;
        const float Speed = 14f, Hover = 2.4f, WorkDistance = 0.6f, BuildDistance = 1.6f;
        static readonly Color RepairBeam = new(0.4f, 2.6f, 1.9f, 0.9f);
        static readonly Color BuildBeam = new(0.5f, 1.4f, 3f, 0.9f);

        readonly Transform root;
        readonly CitadelPalette palette;
        readonly FxSystem fx;
        readonly List<Drone> drones = new();

        public int RepairDrones { get; private set; }

        public DroneSystem(Transform root, CitadelPalette palette, FxSystem fx)
        {
            this.root = root;
            this.palette = palette;
            this.fx = fx;
        }

        public void Tick(float dt, Fortress fortress, ConstructionSystem construction, Func<Structure, float> top, Action<Structure, float> repair)
        {
            Sync(fortress, construction);
            foreach (var job in construction.Jobs)
                job.Attended = false;
            int builder = 0;
            foreach (var d in drones)
            {
                d.Phase += dt;
                Vector3 goal;
                bool working = false;
                BuildJob job = null;
                if (d.Builder)
                {
                    // Builder i tends job i; along a dragged wall it moves with the part being finished.
                    job = builder < construction.Jobs.Count && builder < construction.Parallel ? construction.Jobs[builder] : null;
                    builder++;
                    d.Target = job == null ? null : job.Targets[Mathf.Min(job.Targets.Count - 1, (int)(job.Progress * job.Targets.Count))];
                }
                else
                {
                    if (d.Target != null && (d.Target.Destroyed || d.Target.Health >= d.Target.MaxHealth - 0.5f))
                        d.Target = null;
                    if (d.Target == null)
                        d.Target = MostDamaged(fortress);
                }

                if (d.Target != null)
                {
                    goal = d.Target.Center + Vector3.up * (top(d.Target) + Hover);
                    float reach = d.Builder ? BuildDistance : WorkDistance;
                    working = (goal - d.Position).sqrMagnitude < reach * reach;
                    if (job != null)
                        job.Attended = working;   // the job only moves on while its drone is here
                }
                else
                    goal = d.Home.Center + Vector3.up * (top(d.Home) + 1.2f);

                d.Position = Vector3.MoveTowards(d.Position, goal, Speed * dt);
                if (working)
                {
                    Vector3 spot = d.Target.Center + Vector3.up * Mathf.Max(top(d.Target) * 0.8f, 0.5f);
                    fx.Tracer(d.Position + Vector3.down * 0.3f, spot, d.Builder ? BuildBeam : RepairBeam, 0.1f, 0.08f);
                    if (!d.Builder)
                        repair(d.Target, RepairPerSecond * dt);
                }
                d.Body.position = d.Position + Vector3.up * (Mathf.Sin(d.Phase * 3f) * 0.12f);
                d.Body.Rotate(0f, 240f * dt, 0f, Space.World);
            }
        }

        // The finished structure with the least health left (as a share) that no repair drone is already mending.
        Structure MostDamaged(Fortress fortress)
        {
            Structure best = null;
            float bestShare = 0.999f;
            foreach (var s in fortress.Structures)
            {
                if (!s.Built || s.Destroyed || s.Health >= s.MaxHealth - 0.5f)
                    continue;
                float share = s.Health / s.MaxHealth;
                if (share >= bestShare || Tended(s))
                    continue;
                best = s;
                bestShare = share;
            }
            return best;
        }

        bool Tended(Structure s)
        {
            foreach (var d in drones)
                if (!d.Builder && d.Target == s)
                    return true;
            return false;
        }

        // Keeps the set of drones in step with the fortress: two per finished repair bay, and as many builders
        // as there are build slots, based at the workshops in turn (at the keep if there is none).
        void Sync(Fortress fortress, ConstructionSystem construction)
        {
            for (int i = drones.Count - 1; i >= 0; i--)
                if (drones[i].Home.Destroyed && !drones[i].Builder)
                    Remove(i);
            RepairDrones = 0;
            var workshops = new List<Structure>();
            foreach (var s in fortress.Structures)
            {
                if (!s.Built)
                    continue;
                if (s.Kind == StructureKind.Workshop)
                    workshops.Add(s);
                if (s.Kind != StructureKind.RepairBay)
                    continue;
                int have = 0;
                foreach (var d in drones)
                    if (!d.Builder && d.Home == s)
                        have++;
                for (; have < DronesPerBay; have++)
                    Add(s, false);
                RepairDrones += DronesPerBay;
            }

            int builders = 0;
            for (int i = drones.Count - 1; i >= 0; i--)
            {
                if (!drones[i].Builder)
                    continue;
                if (++builders > construction.Parallel)
                    Remove(i);
            }
            for (; builders < construction.Parallel; builders++)
                Add(fortress.Keep, true);
            int n = 0;
            foreach (var d in drones)
                if (d.Builder)
                    d.Home = workshops.Count > 0 ? workshops[n++ % workshops.Count] : fortress.Keep;
        }

        void Add(Structure home, bool builder)
        {
            var body = CitadelParts.Drone(root, palette, builder).transform;
            var d = new Drone { Home = home, Builder = builder, Body = body, Position = home.Center + Vector3.up * (home.Top + 1.2f), Phase = drones.Count * 1.7f };
            body.position = d.Position;
            drones.Add(d);
        }

        void Remove(int i)
        {
            Util.Destroy(drones[i].Body.gameObject);
            drones.RemoveAt(i);
        }
    }
}

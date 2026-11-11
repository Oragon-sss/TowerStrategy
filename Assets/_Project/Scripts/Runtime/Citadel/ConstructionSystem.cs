using System;
using System.Collections.Generic;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    public enum JobKind { Tower, TowerLevel, Gun, Keep, Wall, Module }

    public sealed class BuildJob
    {
        public JobKind Kind;
        public readonly List<Structure> Targets = new();   // one structure, or every metre of a dragged wall
        public ModuleType Gun;
        public float Duration, Elapsed;
        public float StartTop;
        public bool Attended;   // its build drone is hovering over the site (DroneSystem)
        public bool Blocked;    // a bug stands where the next part has to appear (CitadelGame)
        public readonly List<GameObject> Pieces = new();
        public float Progress => Mathf.Clamp01(Elapsed / Duration);
        public Structure Target => Targets[0];

        public string Title => Kind switch
        {
            JobKind.Tower => "Башня",
            JobKind.TowerLevel => "Этаж башни",
            JobKind.Keep => "Донжон",
            JobKind.Wall => $"Стена, {Targets.Count} м",
            JobKind.Gun => Fortress.GunName(Gun),
            _ => Fortress.KindName(Target.Kind),
        };
    }

    // Build queue: jobs run in order, at most `Parallel` at a time (the fortress's build drones).
    public sealed class ConstructionSystem
    {
        public const int BaseParallel = 2;
        public int Parallel = BaseParallel;
        public float Speed = 1f;

        public readonly List<BuildJob> Jobs = new();

        public static float Duration(BuildJob job) => job.Kind switch
        {
            JobKind.Tower or JobKind.TowerLevel => 4f,
            JobKind.Gun => 6f,
            JobKind.Keep => 10f,
            JobKind.Wall => Mathf.Max(1.5f, 0.4f * job.Targets.Count),
            _ => 8f,
        };

        public bool IsBusy(Structure s)
        {
            foreach (var j in Jobs)
                if (j.Targets.Contains(s))
                    return true;
            return false;
        }

        // Drops a destroyed or demolished structure from the queue; a job left with nothing to build is removed.
        public void Forget(Structure s, Action<BuildJob> onCancel)
        {
            for (int i = Jobs.Count - 1; i >= 0; i--)
            {
                var job = Jobs[i];
                int at = job.Targets.IndexOf(s);
                if (at < 0)
                    continue;
                job.Targets.RemoveAt(at);
                if (job.Kind == JobKind.Wall && at < job.Pieces.Count)
                    job.Pieces.RemoveAt(at);   // a wall job has one piece per metre, in the same order
                if (job.Targets.Count > 0)
                    continue;
                Jobs.RemoveAt(i);
                onCancel(job);
            }
        }

        public void Tick(float dt, Action<BuildJob> onProgress, Action<BuildJob> onComplete)
        {
            for (int i = 0; i < Math.Min(Parallel, Jobs.Count); i++)
            {
                var job = Jobs[i];
                // Nothing rises until the drone has arrived, and nothing appears on top of a bug.
                if (job.Attended && !job.Blocked)
                    job.Elapsed += dt * Speed;
                onProgress(job);
                if (job.Elapsed >= job.Duration)
                {
                    Jobs.RemoveAt(i);
                    i--;
                    onComplete(job);
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    public enum JobKind { Block, Module, Core }

    public sealed class BuildJob
    {
        public JobKind Kind;
        public int Row, Col;
        public ModuleType Module;
        public float Duration, Elapsed;
        public float StartTop;
        public readonly List<GameObject> Pieces = new();
        public float Progress => Mathf.Clamp01(Elapsed / Duration);

        public string Title => Kind switch
        {
            JobKind.Block => "Блок",
            JobKind.Core => "Ядро",
            _ => CitadelModel.ModuleName(Module),
        };
    }

    // Build queue: jobs run in order, at most `Parallel` at a time (the citadel's build drones).
    public sealed class ConstructionSystem
    {
        public const int Parallel = 2;
        public static float Duration(JobKind kind) => kind switch { JobKind.Block => 4f, JobKind.Module => 6f, _ => 10f };

        public readonly List<BuildJob> Jobs = new();

        public bool IsBusy(int r, int c)
        {
            foreach (var j in Jobs)
                if (j.Row == r && j.Col == c)
                    return true;
            return false;
        }

        public bool IsActive(BuildJob job) => Jobs.IndexOf(job) < Parallel;

        public void Tick(float dt, Action<BuildJob> onProgress, Action<BuildJob> onComplete)
        {
            for (int i = 0; i < Math.Min(Parallel, Jobs.Count); i++)
            {
                var job = Jobs[i];
                job.Elapsed += dt;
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

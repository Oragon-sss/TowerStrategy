using System;
using TowerStrategy.Citadel;
using UnityEngine;

namespace TowerStrategy.Combat
{
    // Gun sounds (the user's own recordings, cut in _Incoming/Voice). Single-shot guns play a random take per shot;
    // the minigun plays a seamless loop while it is firing and a short tail when it stops.
    [Serializable]
    public sealed class WeaponSounds
    {
        public AudioClip[] Autocannon = Array.Empty<AudioClip>();
        public AudioClip[] HeavyCannon = Array.Empty<AudioClip>();
        public AudioClip MinigunLoop;
        public AudioClip MinigunStop;

        // Automated tests and balance runs switch all gun sound off: they run the game in the background and
        // must stay silent. Guns created while this is set get no audio sources at all.
        public static bool Muted;

        public const float AutocannonVolume = 0.55f;
        public const float HeavyCannonVolume = 1f;
        public const float MinigunVolume = 0.45f;

        // A 3D source on the gun: full volume within 18 m of the camera, fading further out.
        public static AudioSource NewSource(GameObject owner, bool loop)
        {
            var s = owner.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0.85f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = 18f;
            s.maxDistance = 220f;
            s.dopplerLevel = 0f;
            return s;
        }

        public AudioClip[] Shots(ModuleType type) => type switch
        {
            ModuleType.Autocannon => Autocannon,
            ModuleType.HeavyCannon => HeavyCannon,
            _ => Array.Empty<AudioClip>(),
        };

        public static float Volume(ModuleType type) => type switch
        {
            ModuleType.Autocannon => AutocannonVolume,
            ModuleType.HeavyCannon => HeavyCannonVolume,
            _ => MinigunVolume,
        };
    }
}

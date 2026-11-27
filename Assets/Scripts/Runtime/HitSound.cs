using UnityEngine;

namespace SensFinder
{
    /// <summary>A short generated "tick" on hit, so there's no audio asset to ship.</summary>
    public sealed class HitSound
    {
        readonly AudioSource source;
        readonly AudioClip hit;

        public HitSound(GameObject host)
        {
            source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.volume = 0.6f;
            hit = Blip("hit", 1500f, 0.06f);
        }

        public void PlayHit()
        {
            source.PlayOneShot(hit);
        }

        static AudioClip Blip(string name, float freq, float seconds)
        {
            const int rate = 44100;
            int n = (int)(rate * seconds);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float env = Mathf.Exp(-t * 60f);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env;
            }
            var clip = AudioClip.Create(name, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

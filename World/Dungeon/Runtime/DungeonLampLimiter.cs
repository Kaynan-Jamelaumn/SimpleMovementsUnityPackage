using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralDungeon
{
    /// <summary>
    /// Keeps only the lamps nearest to the camera lit (torches, braziers, candles, chandeliers): a floor has a hundred of
    /// them, and real-time lights are what a dungeon costs most. Lamps fade in and out as the camera moves; what glows of
    /// them (flames, crystals) stays. Lights of anything players use (altars, portals, plates, pads) are never touched.
    /// Added to the dungeon root by the builder (Build > Max Lamps Lit; 0 there = off).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DungeonInstance))]
    public sealed class DungeonLampLimiter : MonoBehaviour
    {
        [Tooltip("The most lamps lit at the same time.")]
        [Min(1)] public int maxLit = 28;
        [Tooltip("Lamps farther from the camera than this are dark (meters).")]
        [Min(5f)] public float farthest = 48f;
        [Tooltip("How fast lamps fade in and out (per second).")]
        [Min(0.1f)] public float fadeSpeed = 2.5f;

        private sealed class Lamp
        {
            public Light Light;
            public DungeonFlicker Flicker;
            public float Intensity, Fade = 1f, Score;
            public bool Lit = true;
        }

        private readonly List<Lamp> lamps = new List<Lamp>();
        private readonly Dictionary<Light, Lamp> known = new Dictionary<Light, Lamp>();
        private static readonly Comparison<Lamp> ByScore = (a, b) => a.Score.CompareTo(b.Score);
        private DungeonInstance dungeon;
        private float nextLook, nextScan;

        /// <summary>Lamps lit right now.</summary>
        public int LitCount
        {
            get
            {
                int n = 0;
                foreach (Lamp l in lamps)
                    if (l.Light != null && l.Light.enabled)
                        n++;
                return n;
            }
        }

        private void Awake()
        {
            dungeon = GetComponent<DungeonInstance>();
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                enabled = false;
        }

        private void OnDisable()
        {
            foreach (Lamp l in lamps)
                Show(l, 1f);
            lamps.Clear();
            known.Clear();
            nextLook = nextScan = 0f;
        }

        private void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null || dungeon == null || dungeon.Layout == null)
                return;
            float now = Time.unscaledTime;
            if (now >= nextScan)
            {
                nextScan = now + 2f;
                Scan();
            }
            if (now >= nextLook)
            {
                nextLook = now + 0.2f;
                Choose(cam.transform);
            }
            float step = fadeSpeed * Time.unscaledDeltaTime;
            foreach (Lamp l in lamps)
            {
                float target = l.Lit ? 1f : 0f;
                if (l.Fade != target)
                    Show(l, Mathf.MoveTowards(l.Fade, target, step));
            }
        }

        /// <summary>Looks for lamps that were built or destroyed.</summary>
        private void Scan()
        {
            for (int i = lamps.Count - 1; i >= 0; i--)
                if (lamps[i].Light == null)
                    lamps.RemoveAt(i);
            if (known.Count > lamps.Count + 64)
            {
                known.Clear();
                foreach (Lamp l in lamps)
                    known[l.Light] = l;
            }
            foreach (DungeonSpawned s in dungeon.Spawned(PlacementKind.Light))
            {
                if (s.GetComponentInChildren<Interactable>(true) != null)
                    continue;
                foreach (Light light in s.GetComponentsInChildren<Light>(true))
                {
                    if (known.ContainsKey(light))
                        continue;
                    var lamp = new Lamp { Light = light, Flicker = light.GetComponent<DungeonFlicker>(), Intensity = light.intensity };
                    known[light] = lamp;
                    lamps.Add(lamp);
                    if (light.gameObject.activeInHierarchy && Time.timeSinceLevelLoad > 1f)
                    {
                        // (New lamps come in dark and fade up if they are among the nearest.)
                        lamp.Lit = false;
                        Show(lamp, 0f);
                    }
                }
            }
        }

        /// <summary>The nearest ones, those behind the camera counted as farther away.</summary>
        private void Choose(Transform camera)
        {
            Vector3 eye = camera.position, ahead = camera.forward;
            foreach (Lamp l in lamps)
            {
                l.Score = float.MaxValue;
                if (l.Light == null || !l.Light.gameObject.activeInHierarchy)
                    continue;
                Vector3 d = l.Light.transform.position - eye;
                float distance = d.magnitude;
                float reach = l.Light.range;
                // A lamp whose light can't reach anything in view counts as farther.
                if (Vector3.Dot(d, ahead) < -reach)
                    distance += reach * 2f;
                if (distance - reach > farthest)
                    continue;
                // (A little in favour of those that are lit, so none flickers on and off at the limit.)
                l.Score = distance - (l.Lit ? 1.5f : 0f);
            }
            lamps.Sort(ByScore);
            for (int i = 0; i < lamps.Count; i++)
                lamps[i].Lit = i < maxLit && lamps[i].Score < float.MaxValue;
        }

        private static void Show(Lamp l, float fade)
        {
            l.Fade = fade;
            if (l.Light == null)
                return;
            if (l.Flicker != null)
                l.Flicker.Dim = fade;
            else
                l.Light.intensity = l.Intensity * fade;
            bool on = fade > 0.001f;
            if (l.Light.enabled != on)
                l.Light.enabled = on;
        }
    }
}

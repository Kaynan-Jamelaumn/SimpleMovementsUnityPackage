using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// A wall plate that shoots darts straight ahead (its forward) when a player passes in front of it - or, when
    /// <see cref="triggeredOnly"/>, only when something calls <see cref="Trigger"/> (the arrow launchers of a corridor's
    /// tripwire). Darts fly until they hit something: a character takes damage, a wall stops them.
    /// </summary>
    public class DungeonDartTrap : MonoBehaviour
    {
        [Tooltip("How far ahead it notices players and darts fly (meters).")]
        [Min(1f)] public float range = 9f;
        [Tooltip("How wide the watched lane is (meters).")]
        [Min(0.2f)] public float laneWidth = 1.4f;
        [Tooltip("Seconds between shots.")]
        [Min(0.2f)] public float reload = 1.6f;
        [Tooltip("Dart speed (meters per second).")]
        [Min(1f)] public float speed = 16f;
        [Tooltip("Damage per dart.")]
        [Min(0f)] public float damage = 9f;
        [Tooltip("Element of the darts (Poison for poisoned darts).")]
        public ElementType element = ElementType.Poison;
        [Tooltip("Kinds of characters the darts hurt. A dart still stops at anyone it hits.")]
        public EntityKinds affects = EntityKinds.Players;
        [Tooltip("Height of the muzzle above the trap's base (meters).")]
        public float muzzleHeight = 1.2f;
        [Tooltip("Only shoots when triggered (a tripwire), never by watching its lane.")]
        public bool triggeredOnly;
        [Tooltip("Darts per trigger.")]
        [Min(1)] public int volley = 1;
        [Tooltip("Optional. What it shoots (an arrow, a bolt): pivot at its middle, pointing along +z. Only shown - its colliders are removed. Empty = a thin dart in the trap's own material.")]
        public GameObject dart;

        private struct Dart
        {
            public Transform visual;
            public Vector3 position;
            public float travelled;
        }

        private readonly List<Dart> darts = new List<Dart>();
        private float readyAt;
        private Material material;

        private void Start()
        {
            Renderer r = GetComponentInChildren<Renderer>();
            material = r != null ? r.sharedMaterial : null;
        }

        private Vector3 Muzzle => transform.position + Vector3.up * muzzleHeight + transform.forward * 0.25f;

        private void Update()
        {
            if (!triggeredOnly && Time.time >= readyAt && PlayerInLane())
            {
                readyAt = Time.time + reload;
                Fire();
            }
            for (int i = darts.Count - 1; i >= 0; i--)
            {
                Dart d = darts[i];
                float step = speed * Time.deltaTime;
                bool done = d.travelled + step > range;
                if (ScenePhysics.Raycast(d.position, transform.forward, out RaycastHit hit, step, ~0, QueryTriggerInteraction.Ignore))
                {
                    CombatEntity e = CombatEntity.Resolve(hit.collider);
                    if (e != null && e.IsAlive && (affects & KindOf(e)) != 0)
                        e.ApplyDamage(new DamageInfo { amount = damage, target = e, point = hit.point, direction = transform.forward, type = DamageType.Physical, element = element, form = DamageForm.Pierce });
                    done = true;
                }
                d.position += transform.forward * step;
                d.travelled += step;
                if (d.visual != null)
                    d.visual.position = d.position;
                if (done)
                {
                    if (d.visual != null)
                        Destroy(d.visual.gameObject);
                    darts.RemoveAt(i);
                }
                else
                {
                    darts[i] = d;
                }
            }
        }

        private bool PlayerInLane()
        {
            Vector3 origin = transform.position;
            foreach (CombatEntity p in DungeonPlayers.Each)
            {
                if (p == null || !p.IsAlive)
                    continue;
                Vector3 local = transform.InverseTransformPoint(p.transform.position);
                if (local.z > 0.3f && local.z < range && Mathf.Abs(local.x) < laneWidth * 0.5f && Mathf.Abs(p.transform.position.y - origin.y) < 2.5f && Sees(p))
                    return true;
            }
            return false;
        }

        /// <summary>Nothing solid between the muzzle and the player (a player on the other side of a wall doesn't set it off).</summary>
        private bool Sees(CombatEntity p)
        {
            Vector3 from = Muzzle;
            Vector3 to = p.transform.position + Vector3.up * 1f;
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            if (dist < 0.05f)
                return true;
            if (!ScenePhysics.Raycast(from, dir / dist, out RaycastHit hit, dist, ~0, QueryTriggerInteraction.Ignore))
                return true;
            return CombatEntity.Resolve(hit.collider) == p;
        }

        private static EntityKinds KindOf(CombatEntity e) =>
            e.Kind == CombatEntity.EntityKind.Player ? EntityKinds.Players : e.Kind == CombatEntity.EntityKind.Mob ? EntityKinds.Mobs : EntityKinds.Others;

        /// <summary>Shoots a volley now (ignoring the reload), staggered a little in height.</summary>
        public void Trigger()
        {
            readyAt = Time.time + reload;
            for (int i = 0; i < volley; i++)
                Fire(i * 0.35f - (volley - 1) * 0.175f);
        }

        private void Fire(float lift = 0f)
        {
            GameObject visual;
            if (dart != null)
            {
                visual = Instantiate(dart);
                foreach (Collider c in visual.GetComponentsInChildren<Collider>(true))
                {
                    c.enabled = false;   // (gone only at the end of the frame: it must not stop itself until then)
                    Destroy(c);
                }
            }
            else
            {
                visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(visual.GetComponent<Collider>());
                visual.transform.localScale = new Vector3(0.04f, 0.04f, 0.35f);
                if (material != null)
                    visual.GetComponent<Renderer>().sharedMaterial = material;
            }
            visual.name = "Dart";
            visual.transform.rotation = transform.rotation;
            Vector3 muzzle = Muzzle + Vector3.up * lift;
            darts.Add(new Dart { visual = visual.transform, position = muzzle, travelled = 0f });
            visual.transform.position = muzzle;
        }

        private void OnDestroy()
        {
            foreach (Dart d in darts)
                if (d.visual != null)
                    Destroy(d.visual.gameObject);
        }
    }
}

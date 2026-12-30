#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    // ====================================================================== traps

    /// <summary>Rows the inspectors of traps share: whom they hurt, how much, and in which rhythm.</summary>
    internal static class TrapFields
    {
        private static readonly string[] kinds = { "Players", "Mobs", "Others" };
        private static readonly string[] kindTips = { "Everybody who plays.", "Creatures too: they walk into it like anybody else.", "Whatever else has health: training dummies, things that can be destroyed." };

        /// <summary>Players, mobs, others: things to tick.</summary>
        public static void Hurts(SerializedProperty mask)
        {
            Rect all = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Hurts", SMEditorGUI.TooltipOf(mask)));
            int now = mask.intValue;
            for (int i = 0; i < kinds.Length; i++)
            {
                GUIStyle style = i == 0 ? EditorStyles.miniButtonLeft : i == 1 ? EditorStyles.miniButtonMid : EditorStyles.miniButtonRight;
                bool on = (now & (1 << i)) != 0;
                if (GUI.Toggle(new Rect(all.x + all.width * i / 3f, all.y, all.width / 3f, all.height), on, SMEditorGUI.Text(kinds[i], kindTips[i]), style) != on)
                    mask.intValue = now ^ (1 << i);
            }
            if (now == 0)
                SMEditorGUI.Explain("Nobody: it is only to be looked at.");
        }

        /// <summary>"Fire damage", "damage".</summary>
        public static string Of(SerializedProperty element) =>
            element.enumValueIndex > 0 ? ((ElementType)element.enumValueIndex).ToString().ToLowerInvariant() + " damage" : "damage";

        /// <summary>A number, and what kind of harm it does beside it.</summary>
        public static void Damage(SerializedProperty damage, SerializedProperty element, string per)
        {
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Damage", SMEditorGUI.TooltipOf(damage))));
            SMEditorGUI.Number(row.Left(46f, 8f), damage, SMEditorGUI.TooltipOf(damage));
            if (element != null)
            {
                Rect r = row.Left(Mathf.Min(84f, row.rest.width), 6f);
                int now = EditorGUI.Popup(r, element.enumValueIndex, elements);
                SMEditorGUI.Tip(r, SMEditorGUI.TooltipOf(element));
                if (now != element.enumValueIndex)
                    element.enumValueIndex = now;
            }
            GUI.Label(row.rest, per, SMEditorGUI.MutedLine);
        }

        private static readonly string[] elements = new[] { "Plain" }.Concat(Enum.GetNames(typeof(ElementType)).Skip(1)).ToArray();

        /// <summary>A strip with the times it is dangerous (red) and safe, twelve seconds of them.</summary>
        public static void Rhythm(float active, float safe, float offset)
        {
            const float shown = 12f;
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(false, 16f), SMEditorGUI.Text("Rhythm", "Twelve seconds of it: red is when it hurts."));
            SMEditorGUI.Paint(r, SMEditorGUI.GrooveColor);
            float cycle = Mathf.Max(0.1f, active + safe);
            for (float t = -Mathf.Repeat(offset, cycle); t < shown; t += cycle)
            {
                float a = Mathf.Max(0f, t), b = Mathf.Min(shown, t + active);
                if (b > a)
                    SMEditorGUI.Paint(new Rect(r.x + r.width * a / shown, r.y, r.width * (b - a) / shown, r.height), SMEditorGUI.Bad);
            }
            for (int s = 1; s < (int)shown; s++)
                SMEditorGUI.Paint(new Rect(r.x + r.width * s / shown, r.yMax - 4f, 1f, 4f), SMEditorGUI.LineColor);
        }

        /// <summary>The shift of its rhythm, with a button for any other one.</summary>
        public static void Shift(SerializedProperty offset, float cycle)
        {
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Begins", SMEditorGUI.TooltipOf(offset))));
            SMEditorGUI.Number(row.Left(46f, 8f), offset, SMEditorGUI.TooltipOf(offset));
            if (GUI.Button(row.Right(60f), SMEditorGUI.Text("Any", "Some other moment, so that it does not move in step with its neighbours."), EditorStyles.miniButton))
            {
                GUIUtility.keyboardControl = 0;
                offset.floatValue = Mathf.Round(UnityEngine.Random.value * Mathf.Max(0.1f, cycle) * 10f) / 10f;
            }
            GUI.Label(row.rest, "s earlier", SMEditorGUI.MutedLine);
        }
    }

    /// <summary>Inspector for a zone that hurts: spikes, fire jets, spore vents, lava.</summary>
    [CustomEditor(typeof(DungeonHazard)), CanEditMultipleObjects]
    public class DungeonHazardEditor : DungeonObjectEditor
    {
        private static readonly string[] timings = { "All The Time", "In A Rhythm" };
        private static readonly string[] timingMeans = { "Whoever stands in it is hurt.", "Dangerous for a while, then safe for a while: one watches, and passes in between." };
        private static readonly string[] types = { "Defense", "Magic Resistance", "Nothing" };
        private static readonly string[] forms = { "Without A Shape", "Slash", "Pierce", "Blunt", "Bite", "Claw", "Crush" };

        private bool zone, parts;

        protected override string What
        {
            get
            {
                var h = (DungeonHazard)target;
                string how = $"Whoever stands in it takes {h.damage:0.#} {TrapFields.Of(P("element"))} every {h.interval:0.##} s";
                return h.timing == DungeonHazard.Timing.Constant ? how + "." : $"{how}, but only for {h.activeSeconds:0.#} s out of every {h.activeSeconds + h.inactiveSeconds:0.#} s.";
            }
        }

        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);
        protected override bool Moves => ((DungeonHazard)target).spikeRise > 0f;
        protected override string NeedsCollider => "It hurts nobody";

        protected override void Look()
        {
            zone = Root.GetComponents<Collider>().Any(c => c.isTrigger);
            parts = Root.GetComponentsInChildren<Transform>(true).Any(t => t != Root && t.name == "Active");
        }

        protected override void DrawChecks()
        {
            if (!zone && Root.GetComponent<Collider>() != null && SMEditorGUI.Note("It has no zone of its own: its collider becomes one when the game starts, and is not solid any more.", MessageType.Info, "Add A Zone", "A box that is a trigger, round all that is seen of it and at least one metre high."))
                later += () => AddBox(Root.gameObject, true, 1f);
            if (!P("applyDamage").boolValue)
                SMEditorGUI.Note("It deals no damage itself: its On Hit event, or a script of yours, has to.", MessageType.Info);
        }

        protected override void DrawNow() => Says("Now", ((DungeonHazard)target).IsActive ? "Dangerous" : "Safe");

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Hazard.Hurts", "What It Does", null, true, "How much it hurts, how often, and whom."))
            {
                TrapFields.Damage(P("damage"), P("element"), "a hit");
                DungeonFields.Number(P("interval"), "A Hit Every", "seconds", least: 0.05f);
                Choice(P("damageType"), "Softened By", types);
                Choice(P("form"), "Wounds Like", forms);
                TrapFields.Hurts(P("affects"));
            }
            SerializedProperty timing = P("timing"), on = P("activeSeconds"), off = P("inactiveSeconds"), offset = P("phaseOffset");
            if (!SMEditorGUI.Section("Hazard.When", "When It Is Dangerous", null, true))
                return;
            if (DungeonFields.Choice(timing, "Dangerous", timings, timingMeans) == 1)
            {
                Vector2 was = new Vector2(on.floatValue, off.floatValue);
                DungeonFields.Number(on, "Hurts For", "seconds", least: 0.05f);
                DungeonFields.Number(off, "Safe For", "seconds", least: 0.05f);
                TrapFields.Shift(offset, was.x + was.y);
                TrapFields.Rhythm(was.x, was.y, offset.floatValue);
                if (!parts)
                    SMEditorGUI.Explain("Parts of it named \"Active\" are only seen while it is dangerous: flames, clouds of spores.");
            }
            DungeonFields.Number(P("spikeRise"), "Spikes Rise", P("spikeRise").floatValue <= 0f ? "m (0 = nothing moves)" : "m: all its parts do");
        }

        private static void Choice(SerializedProperty p, string label, string[] names) => DungeonFields.Choice(p, label, names);
    }

    /// <summary>Inspector for a wall plate that shoots.</summary>
    [CustomEditor(typeof(DungeonDartTrap)), CanEditMultipleObjects]
    public class DungeonDartTrapEditor : DungeonObjectEditor
    {
        private static readonly string[] when = { "Somebody Walks By", "It Is Set Off" };
        private static readonly string[] whenMeans = { "It shoots at players who pass in front of it.", "It waits for a tripwire, a lever or a pressure plate." };

        private List<DungeonTripwire> wires = new List<DungeonTripwire>();
        private List<DungeonObjectMoves.Cause> causes = new List<DungeonObjectMoves.Cause>();

        private DungeonDartTrap Trap => (DungeonDartTrap)target;

        protected override string What
        {
            get
            {
                string each = $"{Trap.damage:0.#} {TrapFields.Of(P("element"))}";
                return Trap.triggeredOnly
                    ? $"Shoots {(Trap.volley == 1 ? "a dart" : $"{Trap.volley} darts")} of {each} along its blue arrow when something sets it off."
                    : $"Shoots a dart of {each} along its blue arrow whenever a player passes in front of it, {Trap.range:0.#} m far.";
            }
        }

        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, true, "arrowLauncher");
        protected override bool Moves => false;

        protected override void Look()
        {
            wires = InPrefab ? new List<DungeonTripwire>() : Around<DungeonTripwire>();
            causes = InPrefab ? new List<DungeonObjectMoves.Cause>() : DungeonObjectMoves.Causes(this, Trap);
        }

        private List<DungeonTripwire> Wires() => wires.Where(w => w != null && w.launchers != null && w.launchers.Contains(Trap)).ToList();

        protected override void DrawNow() => Try(("Shoot", "Sets it off.", true, Trap.Trigger));

        protected override void DrawChecks()
        {
            if (!InPrefab && Trap.triggeredOnly && causes.Count == 0 && Wires().Count == 0)
                SMEditorGUI.Note("Nothing sets it off: it never shoots. Give it a tripwire or a lever below.", MessageType.Warning);
        }

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Dart.When", "When It Shoots", null, true))
            {
                SerializedProperty only = P("triggeredOnly");
                Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("When", SMEditorGUI.TooltipOf(only)));
                int at = only.boolValue ? 1 : 0, now = EditorGUI.Popup(r, at, when);
                if (now != at)
                    only.boolValue = now == 1;
                SMEditorGUI.Explain(whenMeans[at]);
                if (!InPrefab)
                {
                    Linked(Wires(), wires, "+ Tripwire", "No tripwire.", w => Write(w, so => DungeonTripwireEditor.Toggle(so.FindProperty("launchers"), Trap)));
                    DungeonObjectMoves.DrawCauses(this, Trap, causes, "+ Lever, Plate", "No lever and no plate.", ref later);
                }
                DungeonFields.Number(P("reload"), "Then Loads For", "seconds", least: 0.2f);
                if (at == 1)
                    DungeonFields.Number(P("volley"), "Shoots", P("volley").intValue == 1 ? "dart at a time" : "darts at a time", least: 1f);
                else
                    DungeonFields.Number(P("laneWidth"), "Watches", "m to both sides together", least: 0.2f);
            }
            if (!SMEditorGUI.Section("Dart.What", "What It Shoots", null, true))
                return;
            TrapFields.Damage(P("damage"), P("element"), "a dart");
            TrapFields.Hurts(P("affects"));
            DungeonFields.Number(P("range"), "Flies", "m", least: 1f);
            DungeonFields.Number(P("speed"), "How Fast", "m a second", least: 1f);
            DungeonFields.Number(P("muzzleHeight"), "From", "m above its foot", least: -10f);
            SMEditorGUI.AssetField(P("dart"), new GUIContent("Looks Like", SMEditorGUI.TooltipOf(P("dart"))), null);
        }

        protected override void DrawInScene()
        {
            Vector3 from = Root.position + Vector3.up * Trap.muzzleHeight + Root.forward * 0.25f, side = Root.right * (Trap.laneWidth * 0.5f);
            using (new Handles.DrawingScope(SMEditorGUI.Bad))
            {
                Handles.DrawLine(from, from + Root.forward * Trap.range);
                if (!Trap.triggeredOnly)
                {
                    Vector3 floor = Root.position + Vector3.up * 0.03f, end = Root.forward * Trap.range;
                    Handles.DrawLine(floor - side, floor - side + end);
                    Handles.DrawLine(floor + side, floor + side + end);
                    Handles.DrawLine(floor - side + end, floor + side + end);
                }
            }
            foreach (DungeonTripwire w in Wires())
                Thread(from, w.transform.position, SMEditorGUI.Warn);
        }
    }

    /// <summary>Inspector for a wire across a passage: which launchers it sets off.</summary>
    [CustomEditor(typeof(DungeonTripwire)), CanEditMultipleObjects]
    public class DungeonTripwireEditor : DungeonObjectEditor
    {
        private List<DungeonDartTrap> traps = new List<DungeonDartTrap>();
        private bool wire;

        private DungeonTripwire Wire => (DungeonTripwire)target;
        protected override string What => InPrefab
            ? "A thin wire across a passage. In a generated dungeon it sets off the arrow launchers of its corridor; for one placed by hand they are chosen where it stands."
            : "A thin wire across a passage. Whoever walks into it sets off its arrow launchers.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "tripwire");
        protected override bool Moves => false;

        protected override void Look()
        {
            traps = InPrefab ? new List<DungeonDartTrap>() : Around<DungeonDartTrap>();
            wire = Root.Find("Wire") != null;
        }

        protected override void DrawNow() => Try(("Set It Off", "As if somebody walked into it.", true, Wire.Trip));

        protected override void DrawChecks()
        {
            if (InPrefab || Wire.launchers.Exists(l => l != null))
                return;
            if (traps.Count == 0)
                SMEditorGUI.Note("It sets nothing off: there is no arrow launcher in the open scenes.", MessageType.Warning);
            else if (SMEditorGUI.Note("It sets nothing off yet.", MessageType.Warning, "Take The Near Ones", "The arrow launchers within 8 m of it, or the nearest one."))
                later += () =>
                {
                    List<DungeonDartTrap> near = traps.Where(t => (t.transform.position - Root.position).magnitude <= 8f).ToList();
                    if (near.Count == 0)
                        near.Add(traps.OrderBy(t => (t.transform.position - Root.position).sqrMagnitude).First());
                    foreach (DungeonDartTrap t in near)
                        Write(Wire, so => Toggle(so.FindProperty("launchers"), t));
                };
        }

        /// <summary>Puts something into a list of objects, or takes it out.</summary>
        internal static void Toggle(SerializedProperty list, Object it)
        {
            bool found = false;
            for (int i = list.arraySize - 1; i >= 0; i--)
            {
                Object there = list.GetArrayElementAtIndex(i).objectReferenceValue;
                found |= there == it;
                if (there != null && there != it)
                    continue;
                // (A reference is emptied by the first deletion in older versions of Unity.)
                list.GetArrayElementAtIndex(i).objectReferenceValue = null;
                list.DeleteArrayElementAtIndex(i);
            }
            if (found)
                return;
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = it;
        }

        protected override void DrawOwn()
        {
            if (!InPrefab && SMEditorGUI.Section("Wire.Sets", "What It Sets Off", null, true, "The arrow launchers that shoot when somebody walks into it."))
                Linked(Wire.launchers.Where(l => l != null).ToList(), traps, "+ Launcher", "Nothing.", t => Write(Wire, so => Toggle(so.FindProperty("launchers"), t)));
            if (!SMEditorGUI.Section("Wire.Itself", "The Wire", null, true))
                return;
            SerializedProperty half = P("halfLength");
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Length", "From wall to wall (metres), along the red arrow of its transform.")));
            EditorGUI.BeginChangeCheck();
            float length = EditorGUI.DelayedFloatField(row.Left(46f, 8f), half.floatValue * 2f);
            if (EditorGUI.EndChangeCheck())
                half.floatValue = Mathf.Max(0.2f, length) * 0.5f;
            GUI.Label(row.rest, "m", SMEditorGUI.MutedLine);
            DungeonFields.Number(P("rearm"), "Again After", "seconds", least: 0.5f);
            DungeonFields.Toggle(P("sneakOver"), "Crouch To Pass", "Crouched players step over it without setting it off.");
            if (!wire)
                SMEditorGUI.Explain("A part of it named \"Wire\" is hidden after it went off, until it is ready again.");
        }

        protected override void DrawInScene()
        {
            Vector3 a = Root.position - Root.right * Wire.halfLength, b = Root.position + Root.right * Wire.halfLength;
            using (new Handles.DrawingScope(SMEditorGUI.Warn))
                Handles.DrawLine(a + Vector3.up * 0.25f, b + Vector3.up * 0.25f);
            foreach (DungeonDartTrap t in Wire.launchers)
                if (t != null)
                    Thread(Root.position + Vector3.up * 0.25f, t.transform.position + Vector3.up * t.muzzleHeight, SMEditorGUI.Warn);
        }
    }

    /// <summary>Inspector for a blade or a log that swings across a passage.</summary>
    [CustomEditor(typeof(DungeonBladeTrap)), CanEditMultipleObjects]
    public class DungeonBladeTrapEditor : DungeonObjectEditor
    {
        private static readonly string[] ways = { "From Side To Side", "Back And Forth" };
        private static readonly string[] wayMeans = { "Across the way: a blade one has to pass at the right moment.", "Along the way: a log that swings down a corridor." };

        private readonly PosedView view = new PosedView(new Vector2(200f, 10f));
        private Transform pivot, blade;

        private DungeonBladeTrap Trap => (DungeonBladeTrap)target;
        protected override string What => $"It swings across the way, there and back in {Trap.period:0.#} s. Whoever it hits takes {Trap.damage:0.#} damage{(Trap.knockback > 0f ? " and is pushed along" : "")}.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);

        protected override void OnDisable()
        {
            base.OnDisable();
            view.Dispose();
        }

        protected override void Changed()
        {
            base.Changed();
            view.Forget();
        }

        protected override void Look()
        {
            pivot = Trap.swings != null ? Trap.swings : Root.Find("Pivot");
            if (pivot == null && Root.childCount > 0)
                pivot = Root.GetChild(0);
            blade = Trap.cuts != null ? Trap.cuts : pivot != null ? pivot.Find("Blade") : null;
        }

        protected override void DrawChecks()
        {
            if (pivot == null)
                SMEditorGUI.Note("Nothing of it can swing: the model is one piece. The part that swings has to be a child of this object, with its pivot at the top.", MessageType.Warning);
        }

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Blade.Swings", "How It Swings", null, true))
            {
                DungeonFields.Choice(P("axis"), "It Swings", ways, wayMeans);
                DungeonFields.Slider(P("amplitude"), "How Far", 5f, 85f, "°");
                DungeonFields.Number(P("period"), "There And Back", "seconds", least: 0.3f);
                TrapFields.Shift(P("phaseOffset"), P("period").floatValue);
                if (pivot != null)
                    Pose(view, "Middle", "Out", copy =>
                    {
                        Transform part = PosedView.Same(pivot, Root, copy.transform);
                        return part != null ? at => part.localRotation = Trap.axis == DungeonBladeTrap.SwingAxis.Sideways ? Quaternion.Euler(0f, 0f, at * Trap.amplitude) : Quaternion.Euler(at * Trap.amplitude, 0f, 0f) : (Action<float>)null;
                    }, -1f);
            }
            if (SMEditorGUI.Section("Blade.Hurts", "What It Does", null, true))
            {
                TrapFields.Damage(P("damage"), null, "a hit");
                DungeonFields.Number(P("knockback"), "Pushes", P("knockback").floatValue <= 0f ? "m a second (0 = not at all)" : "m a second");
                TrapFields.Hurts(P("affects"));
            }
            if (!SMEditorGUI.Section("Blade.Parts", "Its Parts", null, false, "Which part swings, and which part of that cuts."))
                return;
            Part(P("swings"), "Swings", pivot != null && Trap.swings == null ? pivot : null, "None");
            Part(P("cuts"), "Cuts", blade != null && Trap.cuts == null ? blade : null, "Its Lowest Part");
            EditorGUILayout.PropertyField(P("bladeSize"), SMEditorGUI.Text("Hits (Size)", "How large what hits is (metres): a box round the middle of the part that cuts."));
            if (blade != null && GUI.Button(EditorGUILayout.GetControlRect(false, 20f), SMEditorGUI.Text("Measure The Blade", "Takes the size of the part that cuts.")) && DungeonModelParts.TryMeasure(blade, blade, out Bounds b))
            {
                Vector3 s = blade.lossyScale;
                float To(float size, float scale) => Mathf.Max(0.05f, Mathf.Round(Mathf.Abs(size * scale) * 100f) / 100f);
                P("bladeSize").vector3Value = new Vector3(To(b.size.x, s.x), To(b.size.y, s.y), To(b.size.z, s.z));
            }
        }
    }

    // ====================================================================== shrines and other things to use

    /// <summary>Inspector for a shrine that blesses.</summary>
    [CustomEditor(typeof(DungeonShrine)), CanEditMultipleObjects]
    public class DungeonShrineEditor : DungeonObjectEditor
    {
        protected override string What => "Praying at it gives everybody near one of its blessings for a while.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);
        protected override bool Moves => false;

        protected override void DrawOwn()
        {
            SerializedProperty list = P("blessings"), lasts = P("duration");
            if (!SMEditorGUI.Section("Shrine.Gives", "What It Gives", list.arraySize == 0 ? "the usual ones" : null, true, "One of its blessings, by chance."))
                return;
            DungeonFields.Number(lasts, "Lasts", $"seconds = {lasts.floatValue / 60f:0.#} minutes", least: 1f);
            DungeonFields.Number(P("radius"), "For Everybody", "m around it");
            if (list.arraySize == 0)
            {
                SMEditorGUI.Explain(string.Join("\n", DungeonShrine.Defaults().Select(b => $"<b>{b.name}</b>: {b.description}")));
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 21f), SMEditorGUI.Text("Change Them", "Puts these four into its own list, to be changed.")))
                    later += () =>
                    {
                        Undo.RecordObject(target, "Blessings of its own");
                        ((DungeonShrine)target).blessings = DungeonShrine.Defaults();
                        EditorUtility.SetDirty(target);
                    };
            }
            else
                EditorGUILayout.PropertyField(list, SMEditorGUI.Text("Blessings", "One is picked by chance. An empty list means the usual four."), true);
        }

        protected override void DrawInScene() => Ring(Root.position, ((DungeonShrine)target).radius, SMEditorGUI.Good, "blessed up to here");
    }

    /// <summary>Inspector for an altar that wants something for what it gives.</summary>
    [CustomEditor(typeof(DungeonGamblingAltar)), CanEditMultipleObjects]
    public class DungeonGamblingAltarEditor : DungeonObjectEditor
    {
        private static readonly string[] prices = { "Blood", "A Curse" };

        protected override string What => InPrefab
            ? "An altar that takes something and gives something: in a generated dungeon the hidden chest beside it appears."
            : "An altar that takes something from whoever uses it. What it gives is up to a script of yours here (Any Paid); in a generated dungeon the hidden chest beside it appears.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);
        protected override bool Moves => false;

        protected override void DrawOwn()
        {
            if (!SMEditorGUI.Section("Altar.Price", "What It Takes", null, true))
                return;
            if (DungeonFields.Choice(P("price"), "Its Price", prices) == 0)
            {
                DungeonFields.Slider(P("bloodCost"), "Blood", 0.05f, 0.9f, $"= {P("bloodCost").floatValue * 100f:0} % of their health");
                return;
            }
            SerializedProperty list = P("curses"), lasts = P("curseDuration");
            DungeonFields.Number(lasts, "Lasts", $"seconds = {lasts.floatValue / 60f:0.#} minutes", least: 1f);
            if (list.arraySize == 0)
            {
                SMEditorGUI.Explain(string.Join("\n", DungeonGamblingAltar.Defaults().Select(b => $"<b>{b.name}</b>: {b.description}")));
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 21f), SMEditorGUI.Text("Change Them", "Puts these four into its own list, to be changed.")))
                    later += () =>
                    {
                        Undo.RecordObject(target, "Curses of its own");
                        ((DungeonGamblingAltar)target).curses = DungeonGamblingAltar.Defaults();
                        EditorUtility.SetDirty(target);
                    };
            }
            else
                EditorGUILayout.PropertyField(list, SMEditorGUI.Text("Curses", "One is picked by chance. An empty list means the usual four."), true);
        }
    }

    /// <summary>Inspector for a fountain one rests at.</summary>
    [CustomEditor(typeof(DungeonRestPoint)), CanEditMultipleObjects]
    public class DungeonRestPointEditor : DungeonObjectEditor
    {
        protected override string What => "A place to rest: it heals everybody near, and whoever falls comes back here.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);
        protected override bool Moves => false;

        protected override void DrawOwn()
        {
            if (!SMEditorGUI.Section("Rest.Does", "What It Does", null, true))
                return;
            DungeonFields.Chance(P("heal"), "Heals", "Share of their full health they get back.");
            DungeonFields.Number(P("radius"), "Everybody Within", "m");
            DungeonFields.Toggle(P("reviveFallen"), "Revives The Dead", "Dead players of the party stand up again.");
        }

        protected override void DrawInScene() => Ring(Root.position, ((DungeonRestPoint)target).radius, SMEditorGUI.Good, "healed up to here");
    }

    /// <summary>Inspector for herbs and food.</summary>
    [CustomEditor(typeof(DungeonHerb)), CanEditMultipleObjects]
    public class DungeonHerbEditor : DungeonObjectEditor
    {
        protected override string What => "Herbs or food: it heals the one who takes it. Nobody who is well can waste it.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);

        protected override void DrawOwn()
        {
            if (!SMEditorGUI.Section("Herb.Does", "What It Does", null, true))
                return;
            DungeonFields.Chance(P("heal"), "Heals", "Share of their full health they get back.");
            DungeonFields.Words(P("verb"), "The Prompt Says");
            DungeonFields.Words(P("message"), "Then They Read");
        }
    }

    /// <summary>Inspector for a nest that hatches creatures.</summary>
    [CustomEditor(typeof(DungeonNest)), CanEditMultipleObjects]
    public class DungeonNestEditor : DungeonObjectEditor
    {
        protected override string What => "Creatures keep hatching from it while players are near, until it is destroyed.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "nest");
        protected override string NeedsCollider => "Weapons cannot hit it";

        protected override void DrawNow()
        {
            var nest = (DungeonNest)target;
            Says("Now", nest.Destroyed ? "Destroyed" : $"{nest.Health:0} of {nest.health:0} health left");
        }

        protected override void DrawChecks()
        {
            if (!InPrefab && Its.GetComponentInParent<DungeonInstance>() == null)
                SMEditorGUI.Note("Nothing hatches from it here: what does is said by the dungeon it is generated in. Make it a prefab, and put it into one.", MessageType.Info);
        }

        protected override void DrawOwn()
        {
            if (SMEditorGUI.Section("Nest.Hatches", "What Hatches", null, true, "How many, how fast. Which creatures: the cheapest ones the dungeon's mob table allows in that room."))
            {
                DungeonFields.Number(P("spawnInterval"), "One Every", "seconds", least: 0.5f);
                DungeonFields.Number(P("maxAlive"), "At Most", "alive at once", least: 1f);
                DungeonFields.Number(P("maxSpawns"), "In All", P("maxSpawns").intValue == 0 ? "(0 = until it is destroyed)" : "of them");
                DungeonFields.Number(P("activationRadius"), "Players Within", "m", least: 1f);
            }
            if (!SMEditorGUI.Section("Nest.Destroyed", "Destroying It", null, true))
                return;
            DungeonFields.Number(P("health"), "Health", $"points ({Mathf.CeilToInt(1f / Mathf.Max(0.05f, P("stomp").floatValue))} stomps)", least: 1f);
            DungeonFields.Chance(P("stomp"), "One Stomp Takes");
        }

        protected override void DrawInScene() => Ring(Root.position, ((DungeonNest)target).activationRadius, SMEditorGUI.Bad, "awake from here");
    }

    /// <summary>Inspector for vines and ropes to climb.</summary>
    [CustomEditor(typeof(DungeonClimbable)), CanEditMultipleObjects]
    public class DungeonClimbableEditor : DungeonObjectEditor
    {
        protected override string What => "Something to climb: vines, a rope, a giant root. Inside its box, Jump or forward goes up, Crouch or back goes down.";
        protected override bool Moves => false;

        protected override void DrawOwn()
        {
            if (!SMEditorGUI.Section("Climb.How", "Climbing", null, true))
                return;
            DungeonFields.Number(P("speed"), "How Fast", "m a second", least: 0.2f);
            DungeonFields.Number(P("mantle"), "Over The Edge", "m a second, at the top");
            var box = Root.GetComponent<BoxCollider>();
            if (box != null)
                Says("Its Box", $"{box.size.x:0.#} × {box.size.z:0.#} m, {box.size.y:0.#} m high", "The box collider of this object: it should reach a little over the upper floor.");
        }
    }

    /// <summary>Inspector for a platform that goes back and forth: the points it goes between, to be moved in the scene.</summary>
    [CustomEditor(typeof(DungeonMovingPlatform)), CanEditMultipleObjects]
    public class DungeonMovingPlatformEditor : DungeonObjectEditor
    {
        private DungeonMovingPlatform It => (DungeonMovingPlatform)target;

        protected override string What => "A platform that goes back and forth, and carries whoever stands on it.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "movingPlatform");
        protected override string NeedsCollider => "Nobody can stand on it";

        protected override void DrawChecks()
        {
            if (InPrefab || It.waypoints.Count >= 2)
                return;
            if (SMEditorGUI.Note("It stands still: it needs two points to go between.", MessageType.Warning, "Give It A Track", "From where it stands to 6 m in front of it. Then move the points in the scene."))
                later += () => Write(target, so =>
                {
                    SerializedProperty all = so.FindProperty("waypoints");
                    all.arraySize = 2;
                    all.GetArrayElementAtIndex(0).vector3Value = Root.localPosition;
                    all.GetArrayElementAtIndex(1).vector3Value = Root.localPosition + Root.localRotation * Vector3.forward * 6f;
                });
        }

        protected override void DrawOwn()
        {
            if (!InPrefab && SMEditorGUI.Section("Platform.Track", "Its Track", $"{It.waypoints.Count} points", true, "The points it goes to, one after the other, and back again. It starts at the first one."))
                DrawTrack();
            if (!SMEditorGUI.Section("Platform.How", "How It Moves", null, true))
                return;
            DungeonFields.Number(P("speed"), "How Fast", "m a second", least: 0.2f);
            DungeonFields.Number(P("wait"), "Waits", "seconds at each end");
            EditorGUILayout.PropertyField(P("halfSize"), SMEditorGUI.Text("Half Its Size", SMEditorGUI.TooltipOf(P("halfSize"))));
            DungeonFields.Number(P("deckHeight"), "Its Top", "m above its pivot", least: -20f);
            if (InPrefab)
                SMEditorGUI.Explain("A generated dungeon gives it its track, across a chasm.");
        }

        private void DrawTrack()
        {
            SerializedProperty all = P("waypoints");
            for (int i = 0; i < all.arraySize; i++)
            {
                int index = i;
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                GUI.Label(row.Left(52f), "Point " + (i + 1), SMEditorGUI.RowName);
                if (GUI.Button(row.Right(18f, 2f), SMEditorGUI.Text("×", "Takes this point out."), SMEditorGUI.Cross))
                    later += () => Write(target, so => so.FindProperty("waypoints").DeleteArrayElementAtIndex(index));
                if (GUI.Button(row.Right(44f), SMEditorGUI.Text("Here", "To where the platform is now."), EditorStyles.miniButton))
                    all.GetArrayElementAtIndex(i).vector3Value = Root.localPosition;
                Vector3 v = all.GetArrayElementAtIndex(i).vector3Value;
                GUI.Label(row.rest, SMEditorGUI.Text($"{v.x:0.#}, {v.y:0.#}, {v.z:0.#}", "Where it is, seen from its parent. Drag its arrows in the scene."), SMEditorGUI.MutedLine);
            }
            if (GUI.Button(EditorGUILayout.GetControlRect(false, 21f), SMEditorGUI.Text("+ Point Where It Is Now", "Move the platform somewhere, then press this.")))
                later += () => Write(target, so =>
                {
                    SerializedProperty list = so.FindProperty("waypoints");
                    list.arraySize++;
                    list.GetArrayElementAtIndex(list.arraySize - 1).vector3Value = Root.localPosition;
                });
            float way = 0f;
            for (int i = 1; i < It.waypoints.Count; i++)
                way += (It.waypoints[i] - It.waypoints[i - 1]).magnitude;
            if (way > 0f)
                SMEditorGUI.Explain($"{way:0.#} m: {way / Mathf.Max(0.2f, It.speed):0.#} s from one end to the other.");
        }

        protected override void DrawInScene()
        {
            if (InPrefab)
                return;
            Transform up = Root.parent;
            Vector3 World(Vector3 p) => up != null ? up.TransformPoint(p) : p;
            for (int i = 0; i < It.waypoints.Count; i++)
            {
                Vector3 at = World(It.waypoints[i]);
                if (i > 0)
                    Thread(World(It.waypoints[i - 1]), at, SMEditorGUI.Accent);
                Handles.Label(at, "  " + (i + 1));
                if (Application.isPlaying)
                    continue;
                EditorGUI.BeginChangeCheck();
                Vector3 to = Handles.PositionHandle(at, up != null ? up.rotation : Quaternion.identity);
                if (!EditorGUI.EndChangeCheck())
                    continue;
                Undo.RecordObject(It, "Move a point of the track");
                It.waypoints[i] = up != null ? up.InverseTransformPoint(to) : to;
                EditorUtility.SetDirty(It);
            }
        }
    }

    /// <summary>Inspector for the portals inside a dungeon.</summary>
    [CustomEditor(typeof(DungeonPortal)), CanEditMultipleObjects]
    public class DungeonPortalEditor : DungeonObjectEditor
    {
        // (In the order of PortalAction.)
        private static readonly string[] actions = { "Back To The World", "The Dungeon Is Done", "Into The Next Dungeon" };
        private static readonly string[] means =
        {
            "Whoever steps in leaves: they stand before the portal they came through. The dungeon does not count as completed.",
            "Whoever steps in goes back to the world, and the dungeon counts as completed.",
            "Another, harder dungeon is made, and whoever steps in goes on there.",
        };

        protected override string What => InPrefab
            ? "A portal inside a dungeon: its way in or its way out. The dungeon says which of the two it is."
            : "A portal inside a dungeon. (The one in the world that leads into a dungeon has the script Portal.)";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(false, false, "entrancePortal", "exitPortal");
        protected override bool Moves => false;

        protected override void DrawOwn()
        {
            if (!SMEditorGUI.Section("DungeonPortal.Does", "Stepping In", null, true))
                return;
            DungeonFields.Choice(P("action"), "Leads", actions, means);
            DungeonFields.Number(P("armDelay"), "Works After", "seconds");
            DungeonFields.Words(P("playerTag"), "Tag");
        }
    }

    /// <summary>Everything else that players can use in a dungeon, your own kinds too: its settings, and how it is used in words.</summary>
    [CustomEditor(typeof(DungeonInteractable), true), CanEditMultipleObjects]
    public class DungeonInteractableEditor : DungeonObjectEditor
    {
        private static readonly string[] shared =
        {
            "m_Script", "interactionTime", "hasRandomInteractionTime", "minInteractionTime", "maxInteractionTime",
            "interactHold", "holdToUse", "standToUse", "useDistance", "uses", "cooldown",
        };

        private bool own;

        protected override string What => target is DungeonMapTable
            ? "A table with the map of the floor carved into it: whoever studies it knows the floor from then on. (In generated dungeons only: they have the map.)"
            : $"{ObjectNames.NicifyVariableName(target.GetType().Name)}: something players use with their Interact key.";
        internal override DungeonObjectPlaces.Kind Belongs => new DungeonObjectPlaces.Kind(prop: true);

        protected override void Look()
        {
            own = false;
            SerializedProperty p = serializedObject.GetIterator();
            for (bool more = p.NextVisible(true); more && !own; more = p.NextVisible(false))
                own = Array.IndexOf(shared, p.name) < 0;
        }

        protected override void DrawOwn()
        {
            if (own)
                DrawPropertiesExcluding(serializedObject, shared);
        }
    }
}
#endif

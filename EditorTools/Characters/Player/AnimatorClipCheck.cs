#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Finds the states of an Animator Controller's first layer that play nothing (no clip, or a blend tree with an empty
/// slot). Such a state does not keep the last pose: with Write Defaults on, a Humanoid folds into the zero pose of its
/// muscles, half sunk in the floor, for as long as it plays (an empty Fall state: "the player snaps into the ground at
/// every ledge"). On the layers above the first an empty state is fine: it lets the first layer show.
/// </summary>
public static class AnimatorClipCheck
{
    /// <summary>The controller itself, under any override controllers (null when there is none).</summary>
    public static AnimatorController ControllerOf(RuntimeAnimatorController controller)
    {
        while (controller is AnimatorOverrideController o)
            controller = o.runtimeAnimatorController;
        return controller as AnimatorController;
    }

    /// <summary>The first layer's states that play nothing, by name.</summary>
    public static List<string> StatesWithoutClip(RuntimeAnimatorController controller)
    {
        var names = new List<string>();
        foreach (AnimatorState state in Empty(controller))
            names.Add(state.name);
        return names;
    }

    /// <summary>
    /// Gives the first layer's states without a clip the one of its default state: the character stands there until the state
    /// gets a clip of its own. Returns how many it changed.
    /// </summary>
    public static int UseStandingClip(RuntimeAnimatorController controller)
    {
        AnimatorController c = ControllerOf(controller);
        Motion standing = c != null && c.layers.Length > 0 ? StandingMotion(c.layers[0].stateMachine) : null;
        if (standing == null)
            return 0;
        int changed = 0;
        foreach (AnimatorState state in Empty(controller))
        {
            Undo.RecordObject(state, "Use Standing Clip");
            state.motion = standing;
            EditorUtility.SetDirty(state);
            changed++;
        }
        if (changed > 0)
        {
            EditorUtility.SetDirty(c);
            AssetDatabase.SaveAssets();
        }
        return changed;
    }

    /// <summary>What the machine's default state plays (standing), else what the first state with a clip plays.</summary>
    public static Motion StandingMotion(AnimatorStateMachine machine)
    {
        if (machine == null)
            return null;
        if (machine.defaultState != null && Plays(machine.defaultState.motion))
            return machine.defaultState.motion;
        foreach (AnimatorState state in States(machine))
            if (Plays(state.motion))
                return state.motion;
        return null;
    }

    private static List<AnimatorState> Empty(RuntimeAnimatorController controller)
    {
        AnimatorController c = ControllerOf(controller);
        List<AnimatorState> states = c != null && c.layers.Length > 0 ? States(c.layers[0].stateMachine) : new List<AnimatorState>();
        states.RemoveAll(s => Plays(s.motion));
        return states;
    }

    private static List<AnimatorState> States(AnimatorStateMachine machine)
    {
        var states = new List<AnimatorState>();
        if (machine == null)
            return states;
        foreach (ChildAnimatorState child in machine.states)
            if (child.state != null)
                states.Add(child.state);
        foreach (ChildAnimatorStateMachine child in machine.stateMachines)
            states.AddRange(States(child.stateMachine));
        return states;
    }

    /// <summary>A clip, or a blend tree with a clip in every slot.</summary>
    private static bool Plays(Motion motion)
    {
        if (!(motion is BlendTree tree))
            return motion != null;
        ChildMotion[] children = tree.children;
        foreach (ChildMotion child in children)
            if (!Plays(child.motion))
                return false;
        return children.Length > 0;
    }
}
#endif

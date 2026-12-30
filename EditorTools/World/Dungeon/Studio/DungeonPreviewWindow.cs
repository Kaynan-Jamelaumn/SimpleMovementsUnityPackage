#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// World > Dungeon > Dungeon Preview. Makes dungeons from a profile without entering play mode: the map of every
    /// floor with the names of its rooms (coloured by role, distance, height, width...), the room one clicks on it as it looks
    /// in the game and what is in it, figures, a trial of many seeds at once, and a button to build the dungeon into the open
    /// scene. It follows the changes one makes to the profile. (The Dungeon Studio has the same on its last page.)
    /// </summary>
    public class DungeonPreviewWindow : EditorWindow
    {
        [SerializeField] private DungeonProfile profile;
        [SerializeField] private DungeonRequest request = new DungeonRequest { seed = 12345 };

        private DungeonTestView view;

        [MenuItem(SMMenu.Dungeon + "Dungeon Preview...", false, SMMenu.Order.Dungeon + 1)]
        public static void Open() => Window().Show();

        /// <summary>Shows dungeons made from this profile (null = from the default settings).</summary>
        public static void Open(DungeonProfile profile)
        {
            DungeonPreviewWindow w = Window();
            w.profile = profile;
            w.Show();
            w.Repaint();
        }

        private static DungeonPreviewWindow Window() => GetWindow<DungeonPreviewWindow>("Dungeon Preview");

        private void OnEnable()
        {
            minSize = new Vector2(340f, 320f);
            wantsMouseMove = true;
            request ??= new DungeonRequest { seed = 12345 };
            view = new DungeonTestView(Repaint);
            view.Map.Dungeon.Request = request;
        }

        private void OnDisable()
        {
            view?.Dispose();
            view = null;
        }

        private void OnGUI()
        {
            if (view == null)
                return;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(6f);
                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Space(6f);
                    using (new SMEditorGUI.Column(position.width - 14f))
                    {
                        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                        if (profile != null && GUI.Button(row.Right(120f), SMEditorGUI.Text("Open In The Studio", "Everything about this dungeon in one window."), EditorStyles.miniButton))
                            DungeonStudioWindow.Open(profile);
                        profile = (DungeonProfile)EditorGUI.ObjectField(row.rest, SMEditorGUI.Text("Profile", "The dungeon profile to make dungeons from. Empty = the default settings."), profile, typeof(DungeonProfile), false);
                        view.Set(profile);
                        view.Draw(position.width - 14f, position.height - 40f);
                    }
                }
                GUILayout.Space(4f);
            }
        }
    }
}
#endif

#if UNITY_EDITOR
using UnityEditor;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Inspector for a prop table: its entries and what a dungeon adds to them, as a list with pictures (see <see cref="DungeonPropBrowser"/>).</summary>
    [CustomEditor(typeof(DungeonPropTable))]
    public class DungeonPropTableEditor : Editor
    {
        private DungeonPropBrowser browser;

        private void OnEnable() => browser = new DungeonPropBrowser(Repaint);

        private void OnDisable() => browser?.Dispose();

        public override void OnInspectorGUI()
        {
            browser.Set(null, (DungeonPropTable)target);
            browser.DrawStacked();
        }
    }
}
#endif

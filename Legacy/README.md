# Legacy

Old code that **nothing in the game uses**. It is kept in one place so it does not get in the way; the game works without this folder.

| Folder | What it was | State |
|---|---|---|
| `Terrain/` | earlier terrain generators | `FuncationBackUp`, `TerrainGeneratorOld`, `LEGACY_VoronoiGeneratior` are comments only; `NewTerrain` and `SingleTerrain/` compile and use only each other |
| `Dungeon/` | earlier dungeon generators | `BackUp`, `BackUp2`, `NewDungeonGenerator`, `OldOldDungeonGenerator` are comments only; `WallCollision` is not used |
| `Inventory/` | `BackUpWeaponController` (comments only), `OLDSlotValidationManager` (not used) | |
| `UI/` | `UIPlayerManager` (comments only), `LoadingDisplayManager` (no script uses it) | |
| `ComponentValidator.cs` | a helper no script uses | |
| `Vídeos - Atalho.lnk` | a Windows shortcut to a Videos folder that had been copied into the project | |

**Deleting it:** the components here that compile (`NewTerrain`, `SingleTerrainGenerator`, `WallCollision`, `LoadingManager`…) could still sit on an
object of an old scene. Delete the folder, then run *Setup ▸ Check Everything…*: it lists every object with a missing script and can remove them.

Older ways that scenes and prefabs **may still use** are not here but beside their system: `Combat/Abilities/Legacy`,
`Characters/Creation/Legacy`, `World/Dungeon/Legacy`.

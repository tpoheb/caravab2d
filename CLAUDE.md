# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

The project rules, architecture notes and gotchas live in AGENTS.md and apply in full (including the Russian workflow rules: explain the approach and the planned changes before implementing):

@AGENTS.md

Documentation index: [Assets/MD/README.md](Assets/MD/README.md). Docs are in Russian and are kept in sync with code; when behavior changes, update the matching file in `Assets/MD/` (and AGENTS.md if a rule there becomes stale).

## Unity is usually open

The user normally has the project open in Unity Editor (check with `tasklist | grep -i Unity.exe`). While it is open:

- Do not run Unity `-batchmode` against this project path; give the user the menu path to run instead.
- Do not hand-edit `.unity` scene YAML. Scene changes go through Editor menu tools in `Assets/Editor/` (pattern: get or open `TabletopCameraStudySetup.ScenePath`, `Require(!scene.isDirty)`, modify, `EditorSceneManager.SaveScene`, log a `*_READY` marker), or through runtime code that builds UI on first open (e.g. `MapPanelUI.BuildMap`).
- Editing `.cs`, ScriptableObject `.asset` and `.meta` files externally is fine; Unity reimports on focus. A new asset that another asset must reference needs a hand-written `.meta` with a fresh 32-hex `guid` (sprites: `fileID: 21300000`).

## Commands

There is no CLI build or lint; checks are Editor menu commands under **Tools → Проверки** (Assets/Editor/Tests). Each logs a `*_PASSED` marker on success and throws on failure.

| Check | Menu / entry point | Marker |
|---|---|---|
| Quick regression suite (cards, city effects, document cards, trade prices, demand, pause, UI audio assets) | **Автотесты → Запустить быстрый набор** / `DebugAutoTests.Run`, `DebugAutoTests.RunBatch`; report in `Library/DebugAutoTests/results.json` | `DEBUG_AUTO_TESTS_PASSED` |
| Turn phases, deck, shared market | `CardSystemChecks.Run` | `CARD_SYSTEM_CHECKS_PASSED` |
| Deferred city effects (+ document cards + Play Mode route via `RunBatch`) | `CityEffectChecks.Run` / `RunBatch` | `CITY_EFFECT_CHECKS_PASSED` |
| Trade prices / demand | `TradePriceChecks`, `TradeDemandChecks` (`Run` / `RunBatch`) | `TRADE_PRICE_CHECKS_PASSED`, `TRADE_DEMAND_CHECKS_PASSED` |
| Minimap (includes topology) | `MapArtworkChecks.Run`, `MapTopologyChecks.Run` | `MAP_ARTWORK_CHECKS_PASSED`, `MAP_TOPOLOGY_CHECKS_PASSED` |
| Pause menu / end game / UI audio | `PauseMenuChecks.RunAll`, `EndGameChecks.Run`, `UIAudioChecks.Run` | `PAUSE_MENU_CHECKS_PASSED`, `END_GAME_CHECKS_PASSED`, `UI_AUDIO_ASSET_CHECKS_PASSED` |
| Play Mode: main menu, saves, route | `GameMenuPlayModeChecks.RunBatch`, `PauseMenuPlayModeChecks.RunBatch` | `GAME_MENU_PLAY_MODE_CHECKS_PASSED`, `PAUSE_MENU_PLAYMODE_CHECKS_PASSED` |

Running one check headless (only when no Editor has the project open):

```bash
"C:/Program Files/Unity/Hub/Editor/6000.4.0f1/Editor/Unity.exe" -batchmode -nographics -projectPath D:/Gamedev/caravan2d -executeMethod MapArtworkChecks.Run -quit -logFile Logs/check.log
```

`*.RunBatch` methods exit the Editor themselves: omit `-quit`, and for Play Mode checks also omit `-nographics`.

### Compile check without Unity

When Unity is open, verify compilation with dotnet against Unity's generated csproj files:

1. Copy `Library/ScriptAssemblies/*.dll` into `Temp/bin/Debug/` so project references resolve.
2. `dotnet build Assembly-CSharp.csproj -nologo -v:q -clp:ErrorsOnly -p:BuildProjectReferences=false`, then the same for `Assembly-CSharp-Editor.csproj`. Building the game project first refreshes `Temp/bin/Debug/Assembly-CSharp.dll`, which the editor build compiles against.
3. New `.cs` files are missing from the csproj until Unity regenerates it. Build through a temporary wrapper in the repo root, then delete it:

```xml
<Project>
  <Import Project="Assembly-CSharp.csproj" />
  <ItemGroup><Compile Include="Assets\Scripts\UI\NewFile.cs" /></ItemGroup>
</Project>
```

This only proves compilation; it is not an Editor check or a Play Mode run, so say so when reporting.

## Architecture notes beyond AGENTS.md

- Game flow: `MainMenu` → `ApplicationFlow` loads `TabletopCameraStudy`, where `GameSceneBootstrap` (on `Managers`, execution order 1000) creates AI and calls `GameManager.BeginNewGame()` or `Restore()`. Saves go through `GameSaveService` and `SaveGameCatalog` (asset ids, not names). See `Assets/MD/MENU_AND_SAVES.md`.
- The board is a sprite (`TabletopBoard/BoardMap`, `Assets/Art/CameraStudy/BoardMapLandscape.png`, 24×13.66 world units centred at the origin, XZ plane). Cities are `City` prefab instances, and roads are `RoadAA_BB` objects whose children are `Cell` objects. Systems that show the world (e.g. the minimap) read positions from these scene objects rather than keeping their own coordinates; the only exception is `WorldMapArtwork.cityOffsets`, per-city icon nudges (picture pixels, keyed by `CityData`) applied on the minimap only.
- Many UI panels build their content in code on first open, with layout constants in the panel script and sprites from `Assets/Resurses/`. Hide legacy scene children instead of relying on them.

## Repository conventions

- Text files are stored with LF in git (CRLF in the working copy is normalized). Preserve an existing UTF-8 BOM when rewriting a file.
- Docs and in-game text are Russian. GameObject names stay English.
- Development branch: `master1`. Commit only when asked.

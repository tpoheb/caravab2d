# AGENTS.md

This file provides guidance to agents working in this repository. Technical documentation was synchronized with code on 2026-10-06; cards, UI, saves and deferred city effects were updated on 2026-10-18; always verify behavior against `.cs` files.

## Порядок работы с пользователем

- Прежде чем переходить к реализации, подробно объяснять пользователю принципы предлагаемого решения: как оно будет работать, почему выбран этот подход и какие есть существенные ограничения или риски.
- Заранее описывать планируемую реализацию: затрагиваемые системы и файлы, последовательность изменений, ожидаемое поведение и способ проверки результата. Переходить к изменениям после этого объяснения.

## Git

- Основная ветка разработки и синхронизации с GitHub — `master1`.

## Stack

- Unity 6 (6000.4.0f1), C#. Game "1000 Дорог" uses URP 17.4.0; HDRP 17.4.0 is installed but unused by game code.
- No asmdef in `Assets/Scripts/`: game code compiles into Assembly-CSharp. Dreamteck Splines has separate plugin assemblies.
- Build, run and checks go through Unity Editor (`caravan2d.slnx`). No npm/CLI game scripts.

## Checks

- Не создавать дубли или изолированные физические копии проекта без предварительного одобрения пользователя. Если проверка требует отдельной копии, передать пользователю шаги проверки в его Unity Editor.

- Unity Test Framework 1.6.0 is installed; there are no project NUnit `[Test]` / `[UnityTest]` suites.
- Real Editor checks exist in [CardSystemChecks.cs](Assets/Editor/Tests/CardSystemChecks.cs). Run **Tools → Проверки → Фазы хода, колода и общий рынок**, or Unity `-batchmode -nographics -projectPath <project> -executeMethod CardSystemChecks.Run -quit -logFile <log>` when no other Editor has the project open.
- Success is logged as `CARD_SYSTEM_CHECKS_PASSED`. Checks cover weighted draws, discard/refill, shared runtime markets, copied snapshots, background planning, sequential AI and a player turn containing city entry plus the next route's first cell.
- [CityEffectChecks.cs](Assets/Editor/Tests/CityEffectChecks.cs): **Tools → Проверки → Отложенные эффекты в городе**, marker `CITY_EFFECT_CHECKS_PASSED`. `CityEffectChecks.RunBatch` also runs document-card checks and the full menu/save/route Play Mode check; omit `-quit` and `-nographics` because the harness exits itself. Run only when the project is not already open, or use an isolated physical project copy.
- CardSystemChecks alone is not a Play Mode scene run or a player build. For documentation-only changes, check links and consistency; no Unity run is needed.

## Architecture

- Documentation is under [Assets/MD](Assets/MD/README.md), not `Assets/Scripts/MD`. Files in `Design/` describe design intent; do not assume every rule is implemented.
- [GameManager](Assets/Scripts/GameManager.cs) is the player-turn orchestrator and Singleton. FSM: `Idle`, `InCity`, `Moving`, `DrawingCard`, `PreparingEncounter`, `ResolvingEvent`, `InBattle`, `PostEncounter`, `EndingTurn`, `WaitingForAI`.
- One personal player turn contains one road-cell step. After AI completes, player entry from the last cell into a city, free city actions and movement onto the next route's first cell belong to one personal turn. `TurnNumber` advances after AI, before player movement.
- Scene start-up order: `Awake` prepares only the component's own state, `Start` of other components only sets up UI, and `GameSceneBootstrap` (on `Managers`, execution order 1000) creates bots via `AITurnManager.Initialize`, then begins a new game (direct scene play) or waits for `ApplicationFlow` to call `BeginNewGame()` / `Restore()`. Do not start gameplay from other `Start()` methods.
- `StartTurn()` is private and initializes the first turn; it is called from `GameManager.BeginNewGame()`. UI uses `OnPathSelected()`, `RequestEndTurn()` and the draw-card button. `RequestEndTurn()` advances one encounter phase; only PostEncounter ends the turn. `CompleteEventPhase()` resolves the event and opens PostEncounter.
- [DiceSystem.OnDiceRolled](Assets/Scripts/DiceSystem.cs) is an instance `Action<int>` for battle attack only. Dice no longer selects a card type.
- [PlayerToken](Assets/Scripts/PlayerToken.cs) has instance `OnArrivedAtCity` / `OnStepCompleted` events. GameManager and CityManager use `Subscribe()/Unsubscribe()` in `OnEnable()/OnDisable()`; some other systems, including TradeSystem, retain `Awake()/OnDestroy()` subscriptions.
- Dependencies are generally Inspector-injected using `[SerializeField] private`; verify required references in the actual component. ScriptableObjects under `Assets/Data/` provide configuration.
- Scenes: only `MainMenu` and `TabletopCameraStudy` exist and are in the build. TabletopCameraStudy is the single source of the game scene; edit it directly (the old MapPrototipe template, board re-creation and gameplay transfer tools were removed on 2026-11-11).
- Logging: informational messages in game scripts use `GameLog.Info` (compiled out of release builds); use `Debug.LogWarning` / `Debug.LogError` directly for problems. Editor checks keep `Debug.Log` markers.

## Cards

- [CardManager](Assets/Scripts/Card/CardManager.cs) owns one CardDeck, one current card and one discard list. Inspector catalogs `allShadowCards` / `allBattleCards` are preserved for scene references and merged at runtime. TabletopCameraStudy contains 10 document events and 20 enemy encounters; draws use weights only, without difficulty filtering. Serialized minDifficulty/maxDifficulty fields remain for data compatibility and do not affect draws.
- [CardDeck.Draw](Assets/Scripts/Card/CardDeck.cs) selects by positive weight among eligible remaining cards and removes the result. `HideEventCard()` discards completed/cancelled cards once. Refill from discard happens before a draw only when the entire deck is empty.
- CardDeckUI only displays cards and counts from CardManager. CardDisplay is immediate; there is no awaited flip animation or separate gameplay queue in UI.
- CardDeck draws through `GameRandom` (UnityEngine.Random offline, an isolated state in online matches) and belongs on the main thread. The optional `weightSelector` is an extension point; cell/province modifiers are not wired into gameplay yet.
- Reveal opens interactive preparation. Confirming it rolls the battle die or opens the event window; a second confirmation fixes the result and opens PostEncounter. Events apply only on that second confirmation. Loss penalties settle after postcombat; victory rewards are granted before it.
- HandCardData.playTiming defines before/during/after battle/event and InCity flags. HandManager.CanUseCard checks both timing and applicability. Cancellation affects the revealed card; escape works before/during battle; BattlePenaltyReduce works after defeat. The new duration rule still requires clarification: ProcessTurn ticks at the end of the current personal player turn, so a newly gained duration-1 effect can expire that same turn.
- The current card source is `Assets/Data/DocumentCards.json`, based on `1001_Карты_игры.docx` (33 explicitly described, despite a stated total of 40). At the user’s request, four cards requiring absent mechanics were removed entirely: Второй шанс, Цена ошибки, Ложный выпад, Сломанная удача. The included set has 29 cards: 10 events, 10 general hand cards and 9 combat hand cards; importers must not recreate the exclusions. See `Assets/MD/DOCUMENT_CARDS.md` and `DocumentCardChecks.Run`. `BeforeCellEvent` allows preview before drawing; battle retries, risk, retreat and preview state are saved.
- Hand cards are removed from currentHand on use; they do not have their own discard/refill collection.

## AI and economy (`Assets/Scripts/AI/`)

- ITrader is implemented by AITrader (and test fakes); the AITurnManager queue contains AI traders only. GameManager controls the human seats separately and runs AI after the last seat of a round.
- TurnQueue preserves participant/profile order. Initiative fields remain but do not affect ordering. AI trade and movement execute sequentially; player awaits `AITurnManager.ProcessAITurnAndWait()`.
- AI moves by road cells, enters cities for free before the next planning phase, and does not resolve event/battle cards.
- All AI plan against one copied [GameSnapshot](Assets/Scripts/AI/GameSnapshot.cs) via Task.Run. Planning must not mutate the world or call UnityEngine API. Snapshot City/path references are identifiers, not objects to inspect from worker threads.
- Snapshot price curves, stocks, city gold, path lists and per-bot `TraderSnapshot` (gold, city, path, cargo, average prices, seed) are copied on the main thread. AiStrategy reads only the snapshot, never the live AITrader, and uses System.Math plus `System.Random` seeded from the snapshot (TurnQueue draws the turn seed from UnityEngine.Random, so AI decisions replay after loading). Goods are indexed in the snapshot; orders carry the `Item` reference for main-thread execution.
- Path rule: only departures compete — at most one trader leaves onto a road per turn (first in queue); traders already en route always move.
- AI cargo is keyed by `Item` and saved by catalog id; legacy saves with item names resolve through `GameSaveService.ResolveTraderItem`.
- WorldEconomy and TradeSystem use the same `City.RuntimeData`, initialized by CityManager. Never substitute source CityData assets as mutable markets.
- `CityManager.allCities` is the only scene city list; TradeSystem and WorldEconomy reference CityManager instead of keeping their own lists. Add new cities there only.
- Player characteristics: `PlayerStatsConfig` (ScriptableObject, start values only) and `PlayerStats` (scene component on `Managers`, per-session state initialized in `Awake`). Never store session state in ScriptableObjects; systems reference the component, saves store the config asset id.
- Player and AI share one price curve: `MarketPricing` (per-unit price steps, batch quotes, max affordable batch, post-trade price shift). The player adds bargain and card modifiers on top; AI buys/sells partially when gold, stock or city funds are short.

## Gotchas

- PathCellInitializer initializes children tagged `Cell`; PathController caches all direct children and expects a Cell component on each. Keep route children consistent.
- PlayerInventory persists only through GameSaveService / SaveGameCatalog (asset GUID, quantity and average purchase price). Legacy PlayerPrefs inventory saving is removed. Random goods grants/losses, spoilage, contraband/confiscation and goods doubling are excluded from the game; do not restore their cards or importer support. Removed enum values are left as numeric gaps to preserve remaining asset identities.
- BattleCardImporter supports comma CSV and tab TSV with eight positional columns; asset identity is the expected filename including ID and name. Renaming can duplicate an asset.
- ShadowCardCSVImporter reads named columns from `Assets/Data/ShadowCards.csv`; asset filenames also include ID and name.
- TradeDataImporter currently reads comma CSV via `Tools/Trade/Import Trade Data`, updates existing Item.weight, and clears/rebuilds the item list of each city present in the file. Older TSV-only documentation is obsolete.
- BattleCardData.crewLoss / rewardHandCardID exist but are not used by the current BattleManager. CityManager consumes OnEnterCity / ConsumeBonusTrade only on actual arrival: one additional crew salary (limited to available money), and a percentage boost for the next successful sale. Reopening/restoring the city panel does not reapply effects. TradeTransactionHandler consumes modifiers only after validation, including the full fixed sale bonus in city-funds validation and its returned total.

## Online (`Assets/Scripts/Online/`, see `Assets/MD/ONLINE.md`)

- Stage 1 of 4 is implemented: a private room joined by code (up to 4 players), hosted by the player who created it, plus a shared start that loads `TabletopCameraStudy` on every machine.
- Stage 2 is implemented: up to 4 seats on one machine (`GameManager.Seats.cs`). Scene player components always hold the active seat; other seats live in `SeatSave` and are swapped at turn boundaries with `CapturePlayer` / `RestorePlayer` (the save/load methods). A round is seat 1 … seat N, then AI; `TurnNumber` is the round. Any per-player save field must also be added to `SeatSave`, otherwise it leaks to the next player. One seat's bankruptcy ends the game for all.
- Stage 3 is implemented (`OnlineMatch.cs`): every machine runs the same stage-2 seat game. The host sends the start snapshot; player actions are `PlayerCommands` that the host numbers and broadcasts, and every machine executes them in order. State hashes at each seat turn start trigger a host snapshot resync on mismatch. Rules: every new state-changing button must go through `PlayerCommands` (offline it runs the button's original code), and all gameplay randomness must use `GameRandom`, never `UnityEngine.Random` directly. Any disconnect ends the match for everyone (stage 4 adds reconnect).
- Use `com.unity.services.multiplayer` through `MultiplayerService.Instance` / `ISession` (`OnlineRoom`); Netcode for GameObjects is the gameplay stack. `NetworkManager` is created in code (`OnlineNetwork`); scenes contain no network objects.
- While `OnlineRoom.IsInMatch`, saving is disabled (`GameSaveService`) and leaving the game only leaves the room (`ApplicationFlow.Online.cs`). The host leaving closes the room for everyone.
- Online checks need two running instances and a project linked to Unity Cloud; there is no automated check. Multiplayer Play Mode 2.0 (Window → Play Mode → Scenarios) runs additional Editor instances as separate processes that share the project's `Library` (per-instance settings in `Library/VP/`); each process gets its own sign-in profile through `OnlineServices`.

## UI assets

- Use existing sprites from `Assets/Resurses/` for new and updated interface elements. Menu buttons use `Assets/Resurses/Button.png` with sliced borders; preserve their proportions when resizing.

## Code style

- Использовать английские имена объектов Unity (GameObject), отображаемые в Hierarchy и Inspector, включая объекты сцен, префабов и создаваемые во время игры.
- Main game systems use the global namespace; preserve existing explicit namespaces where present.
- Russian comments, logs and Inspector labels. Prefer `_camelCase` private fields, PascalCase public members and `[SerializeField] private` dependencies.
- Prefer static logic taking dependencies as parameters where appropriate (see TradeTransactionHandler). Verify side effects and Unity dependencies before calling a helper from background planning.

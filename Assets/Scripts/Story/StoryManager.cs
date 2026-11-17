using System.Collections.Generic;
using UnityEngine;

namespace StorySystem
{
    /// <summary>
    /// Центральный оркестратор нарративной системы.
    /// Подключи этот компонент к GameObject "StoryManager" на сцене.
    /// Назначь все StoryBeat-ассеты в список allBeats через Inspector.
    /// </summary>
    public partial class StoryManager : MonoBehaviour
    {
        public static StoryManager Instance { get; private set; }

        [Header("Все нарративные вставки проекта")]
        [Tooltip("Перетащи сюда все StoryBeat ScriptableObject'ы из папки Assets")]
        [SerializeField] private List<StoryBeat> allBeats = new List<StoryBeat>();

        [Header("Зависимости")]
        [SerializeField] private StoryWindowUI storyWindowUI;
        [SerializeField] private QuestJournal questJournal;

        // Состояние: какие вставки уже были показаны (beatId)
        private readonly HashSet<string> _shownBeats = new HashSet<string>();

        // Очередь вставок, готовых к показу (показываем по одной)
        private readonly Queue<StoryBeat> _pendingBeats = new Queue<StoryBeat>();
        private StoryBeat _currentBeat;

        // ──────────────────────────────────────────────
        // Lifecycle
        // ──────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            // Подписываемся на игровые события
            GameEvents.OnPlayerArrivedAtCity += HandleArriveAtCity;
            GameEvents.OnEventCardCollected   += HandleEventCardCollected;
            GameEvents.OnItemAddedToInventory += HandleItemAdded;
            GameEvents.OnUnitHired            += HandleUnitHired;
        }

        private void OnDestroy()
        {
            GameEvents.OnPlayerArrivedAtCity -= HandleArriveAtCity;
            GameEvents.OnEventCardCollected   -= HandleEventCardCollected;
            GameEvents.OnItemAddedToInventory -= HandleItemAdded;
            GameEvents.OnUnitHired            -= HandleUnitHired;
        }

        // ──────────────────────────────────────────────
        // Обработчики игровых событий
        // ──────────────────────────────────────────────

        private void HandleArriveAtCity(string cityId)     => CheckAllBeats();
        private void HandleEventCardCollected(string cardId) => CheckAllBeats();
        private void HandleItemAdded(string itemId)        => CheckAllBeats();
        private void HandleUnitHired(string unitType)      => CheckAllBeats();

        // ──────────────────────────────────────────────
        // Проверка условий
        // ──────────────────────────────────────────────

        private void CheckAllBeats()
        {
            bool anyQueued = false;

            GameLog.Info($"[StoryManager] CheckAllBeats. Всего beats: {allBeats.Count}, " +
                      $"StoryStateAdapter: {(StoryStateAdapter.Instance != null ? "OK" : "NULL")}, " +
                      $"LastCity: '{StoryStateAdapter.Instance?.LastVisitedCityId}'");

            foreach (StoryBeat beat in allBeats)
            {
                if (beat == null) { Debug.LogWarning("[StoryManager] Beat = null, пропуск."); continue; }

                bool shown   = _shownBeats.Contains(beat.beatId);
                bool pending = IsAlreadyPending(beat);
                bool met     = !shown && !pending && AllConditionsMet(beat);

                GameLog.Info($"[StoryManager] Beat '{beat.beatId}': показан={shown}, в очереди={pending}, условия={(!shown && !pending ? met.ToString() : "не проверялись")}");

                if (shown || pending || !met) continue;

                _pendingBeats.Enqueue(beat);
                anyQueued = true;
            }

            if (anyQueued || _pendingBeats.Count > 0)
                TryShowNextBeat();
        }

        private bool IsAlreadyPending(StoryBeat beat)
        {
            foreach (StoryBeat b in _pendingBeats)
                if (b.beatId == beat.beatId) return true;
            return false;
        }

        /// <summary>
        /// Проверяет ВСЕ условия вставки (логика AND).
        /// </summary>
        private bool AllConditionsMet(StoryBeat beat)
        {
            foreach (StoryCondition condition in beat.conditions)
            {
                if (!IsConditionMet(condition)) return false;
            }
            return true;
        }

        private bool IsConditionMet(StoryCondition condition)
        {
            switch (condition.conditionType)
            {
                case StoryConditionType.ArriveAtCity:
                    bool cityMatch = StoryStateAdapter.Instance.LastVisitedCityId == condition.targetCityId;
                    GameLog.Info($"[StoryManager] ArriveAtCity: последний город='{StoryStateAdapter.Instance.LastVisitedCityId}', ожидается='{condition.targetCityId}', совпадение={cityMatch}");
                    return cityMatch;

                case StoryConditionType.CollectEventCards:
                    bool countOk = condition.requiredCardCount <= 0
                        || StoryStateAdapter.Instance.CollectedEventCardCount >= condition.requiredCardCount;
                    bool cardOk = string.IsNullOrEmpty(condition.specificCardId)
                        || StoryStateAdapter.Instance.HasEventCard(condition.specificCardId);
                    return countOk && cardOk;

                case StoryConditionType.HaveItemInInventory:
                    return StoryStateAdapter.Instance.GetItemAmount(condition.requiredItemId) >= condition.requiredItemAmount;

                case StoryConditionType.HireUnitByType:
                    return StoryStateAdapter.Instance.HasUnitOfType(condition.requiredUnitType);

                default:
                    Debug.LogWarning($"[StoryManager] Неизвестный тип условия: {condition.conditionType}");
                    return false;
            }
        }

        // ──────────────────────────────────────────────
        // Показ окна
        // ──────────────────────────────────────────────

        private void TryShowNextBeat()
        {
            GameLog.Info($"[StoryManager] TryShowNextBeat: storyWindowUI={(storyWindowUI != null ? "OK" : "NULL")}, IsVisible={storyWindowUI?.IsVisible}, очередь={_pendingBeats.Count}");
            if (storyWindowUI == null) { Debug.LogError("[StoryManager] storyWindowUI не назначен в Inspector!"); return; }
            if (storyWindowUI.IsVisible) return;
            if (_pendingBeats.Count == 0) return;

            StoryBeat beat = _pendingBeats.Dequeue();
            _currentBeat = beat;
            _shownBeats.Add(beat.beatId);

            storyWindowUI.Show(beat, OnWindowClosed);
            questJournal.AddEntry(beat);

            // Дублируем запись в единый журнал игры (вкладка «Квесты»)
            if (!string.IsNullOrEmpty(beat.journalEntry))
                GameEvents.QuestJournalEntry(beat.journalTitle, beat.journalEntry);
        }

        private void OnWindowClosed()
        {
            _currentBeat = null;
            // После закрытия текущего окна — показываем следующее из очереди
            TryShowNextBeat();
        }

        // ──────────────────────────────────────────────
        // Сохранение / загрузка состояния
        // ──────────────────────────────────────────────

        /// <summary>
        /// Возвращает список ID уже показанных вставок для сохранения в SaveData.
        /// </summary>
        public List<string> GetShownBeatIds() => new List<string>(_shownBeats);

        /// <summary>
        /// Восстанавливает состояние из SaveData при загрузке игры.
        /// </summary>
        public void LoadShownBeatIds(List<string> ids)
        {
            _shownBeats.Clear();
            foreach (string id in ids)
                _shownBeats.Add(id);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>Общий запуск регрессионных проверок с независимыми результатами.</summary>
public static class DebugAutoTests
{
    public const string ReportPath = "Library/DebugAutoTests/results.json";
    private static bool _running;

    [Serializable]
    private sealed class Report
    {
        public string startedUtc;
        public string unityVersion;
        public int passed;
        public int failed;
        public List<Result> results = new List<Result>();
    }

    [Serializable]
    private sealed class Result
    {
        public string name;
        public bool passed;
        public long milliseconds;
        public string details;
    }

    [MenuItem("Tools/Проверки/Автотесты/Запустить быстрый набор")]
    public static void Run()
    {
        if (!RunSuite()) throw new InvalidOperationException("Автотесты обнаружили ошибки. Отчёт: " + ReportPath);
    }

    public static void RunBatch()
    {
        if (!Application.isBatchMode)
            throw new InvalidOperationException("Для запуска в редакторе используйте DebugAutoTests.Run.");
        try { EditorApplication.Exit(RunSuite() ? 0 : 1); }
        catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
    }

    [MenuItem("Tools/Проверки/Автотесты/Открыть JSON-отчёт")]
    private static void OpenReport()
    {
        if (File.Exists(ReportPath)) EditorUtility.RevealInFinder(Path.GetFullPath(ReportPath));
        else Debug.Log("Сначала запустите быстрый набор автотестов.");
    }

    private static bool RunSuite()
    {
        if (_running || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            throw new InvalidOperationException("Запустите проверки вне Play Mode после окончания компиляции.");

        _running = true;
        var report = new Report { startedUtc = DateTime.UtcNow.ToString("O"), unityVersion = Application.unityVersion };
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            // Старый успешный отчёт не должен маскировать прерванный запуск.
            File.Delete(ReportPath);
            DeckRegressionChecks.Register((name, test) => Execute(report, name, test));
            Execute(report, "Фазы хода, колода и ИИ", CardSystemChecks.Run);
            Execute(report, "Отложенные эффекты города", CityEffectChecks.Run);
            Execute(report, "Карты документа и сохранение эффектов", DocumentCardChecks.Run);
            Execute(report, "Цены и операции торговли", TradePriceChecks.Run);
            Execute(report, "Спрос и предложение", TradeDemandChecks.Run);
            Execute(report, "Пауза и ожидание ИИ", PauseMenuChecks.Run);
            Execute(report, "Банкротство и бои караванов", EndGameChecks.Run);
            Execute(report, "Ресурсы звуков интерфейса", UIAudioChecks.Run);
            File.WriteAllText(ReportPath, JsonUtility.ToJson(report, true));
            string summary = $"Успешно: {report.passed}; ошибок: {report.failed}. Отчёт: {ReportPath}";
            if (report.failed == 0) Debug.Log("DEBUG_AUTO_TESTS_PASSED — " + summary);
            else Debug.LogError("DEBUG_AUTO_TESTS_FAILED — " + summary);
            return report.failed == 0;
        }
        finally { _running = false; }
    }

    private static void Execute(Report report, string name, Action test)
    {
        var result = new Result { name = name };
        var errors = new List<string>();
        var random = UnityEngine.Random.state;
        var timer = Stopwatch.StartNew();
        void Capture(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                errors.Add(message + "\n" + stack);
        }
        Application.logMessageReceived += Capture;
        try
        {
            UnityEngine.Random.InitState(3471);
            test();
        }
        catch (Exception exception) { errors.Add(exception.ToString()); }
        finally
        {
            Application.logMessageReceived -= Capture;
            UnityEngine.Random.state = random;
            timer.Stop();
        }
        result.milliseconds = timer.ElapsedMilliseconds;
        result.passed = errors.Count == 0;
        result.details = string.Join("\n\n", errors);
        report.results.Add(result);
        if (result.passed) { report.passed++; Debug.Log("[PASS] " + name); }
        else { report.failed++; Debug.LogError("[FAIL] " + name + "\n" + result.details); }
    }
}

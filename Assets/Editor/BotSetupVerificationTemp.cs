using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class BotSetupVerificationTemp
{
    static BotSetupVerificationTemp() => EditorApplication.delayCall += Run;
    private static void Run()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        { EditorApplication.delayCall += Run; return; }
        if (SessionState.GetBool("BotSetupVerificationTemp.PlayRun4", false)) return;
        SessionState.SetBool("BotSetupVerificationTemp.PlayRun4", true);
        try
        {
            GameMenuPlayModeChecks.RunInEditor();
            File.WriteAllText("Library/BotSetupVerificationTemp.txt", DateTime.UtcNow.ToString("O") + " Play Mode checks started.");
        }
        catch (Exception exception)
        {
            File.WriteAllText("Library/BotSetupVerificationTemp.txt", exception.ToString());
            Debug.LogException(exception);
        }
    }
}

using System.Text.RegularExpressions;

namespace RelayClient.Services;

internal static class AppKnowledgeBase
{
    public static bool IsHelpQuestion(string prompt)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        bool aboutApp = Regex.IsMatch(prompt,
            @"\b(?:DevRelay(?: AI)?|RelayClient|HomeServer|Boss Key|Panic Flush|Screen Snip OCR|Auto[- ]Capture Clipboard|Enable Screen Capture Blackout|Watcher Online|Drive Only)\b|\bInject to X:", options);
        bool asksForHelp = Regex.IsMatch(prompt,
            @"\b(?:how (?:do|can|does|to|should)|what (?:is|does|can|are|happened)|where (?:is|do|can)|why (?:does|is|isn't|won't)|help|explain|show me|configure|set up|start|stop|enable|disable|rebind|fix|crashes?)\b",
            options);
        return aboutApp && asksForHelp;
    }

    public static string Describe(string[] keys) => $"""
        You are answering inside DevRelay AI, a Windows WPF RelayClient with a Node.js HomeServer.
        The client writes request files in Data\in and the watcher writes replies in Data\out.
        The mapped installation uses X:\Data. Both programs must use the same configured queue.
        Use this reference only to answer the specific DevRelay question. Explain steps using the actual labels below.
        Skip unrelated features. Treat this description as capabilities for user guidance,
        and never claim you operated the desktop or changed a local file on the user's behalf.

        Toolbar under the message box: choose Claude Code or Codex, a model, an effort and an answer length. Enter sends and Shift+Enter adds a line.
        Gemini is available when HomeServer has a Gemini API key configured. In Settings → Clipboard & Attachments,
        the quota fallback can use Basic ChatGPT or Gemini when a CLI runs out of quota.
        Settings → Appearance contains Enable Screen Capture Blackout, which uses Windows display affinity.
        Appearance also controls the title and Boss Key target. In Clipboard & Attachments, Auto-Capture Clipboard fills an empty draft or queues copied text
        locally until the user sends it. Workspace contains tray controls. History searches saved answers.
        Settings → Hotkeys accepts key combinations; clearing a field disables that shortcut.
        Auto-Capture Clipboard Hotkey: {Label(keys[3])}. It immediately sends the current clipboard text as a prompt
        while leaving the existing draft and attachments alone. It cannot send while a request is in progress.
        Boss Key: {Label(keys[0])}. Appearance offers a scratchpad, static C# editor, or tray target.
        Screen Snip OCR: {Label(keys[1])}. Select an area to insert recognized text in the draft.
        Panic Flush: {Label(keys[2])}. It clears the unsent draft, attachments and clipboard queue.
        Configure local history deletion, session payload cleanup and app exit in Settings → Panic Flush.
        Cleanup cannot stop work already picked up by HomeServer.
        Long code blocks fold after fifteen lines; use Expand Code or Copy Code.
        Code Sandbox can inspect snippets. Run only trusted code; the runner uses local user permissions.
        Inject to X: opens a save dialog and shows a diff before overwriting existing code.
        Files opens a browser rooted at the project directory (X:\RelayClient on the mapped drive). Select a
        file or folder to open, rename, or delete it. Delete sends the selected item to the Recycle Bin
        where Windows supports that operation. On a mapped share without a Recycle Bin, the app asks
        before permanently removing a file or an empty folder. Create files or folders from the same browser.
        The file browser acts as the signed-in Windows user and does not grant additional permissions.
        """;

    private static string Label(string value) => string.IsNullOrWhiteSpace(value) ? "Disabled" : value;
}

using System.Text.Json.Nodes;
using BigBlueFish.DesktopHooks;

int checks = 0;
void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    checks++;
}

bool Parse(string source, string json, out DesktopHookReminder? reminder, out string reason, IReadOnlyDictionary<string, string?>? env = null)
    => DesktopHookParser.TryParse(source, json, env, out reminder, out reason);

Check(!Parse("cursor", "{", out var badJson, out var badJsonReason) && badJson is null && badJsonReason == "invalid-json", "Malformed JSON is discarded");
Check(!Parse("unknown", """{"status":"completed"}""", out _, out var unknownReason) && unknownReason == "unknown-source", "Unknown source is discarded");

var geminiDesktop = """
{
  "executionNum": 1,
  "terminationReason": "model_stop",
  "error": "",
  "fullyIdle": true,
  "conversationId": "ec33ebf9-0cba-4100-8142-c61503f6c587",
  "workspacePaths": ["F:/github/big-blue-fish-desktop-pet"],
  "transcriptPath": "C:/Users/Administrator/.gemini/antigravity/brain/ec33ebf9-0cba-4100-8142-c61503f6c587/.system_generated/logs/transcript.jsonl",
  "artifactDirectoryPath": "C:/Users/Administrator/.gemini/antigravity/brain/ec33ebf9-0cba-4100-8142-c61503f6c587",
  "modelName": "gemini-3.6-flash-medium",
  "lastUserInput": "secret prompt"
}
""";
Check(Parse("gemini", geminiDesktop, out var geminiOk, out var geminiReason) && geminiReason == "", "Gemini desktop idle payload is accepted");
Check(geminiOk is { Source: DesktopHookSource.Gemini, Outcome: DesktopHookOutcome.Completed, ProjectName: "big-blue-fish-desktop-pet" }, "Gemini desktop reminder uses the workspace name");
Check(geminiOk!.Title == "Gemini · big-blue-fish-desktop-pet 已完成", "Gemini completed title includes the project");
Check(geminiOk.Message == "Gemini 在图形界面里做完了这一轮。使用的是 gemini-3.6-flash-medium。", "Gemini completed message names the tool and model, not the transcript");
Check(geminiOk.AnimationId == "工作状态-雀跃庆祝" && geminiOk.ModelName == "gemini-3.6-flash-medium", "Gemini completed reminder plays the celebration clip and keeps a sanitized model name");
Check(!geminiOk.Title.Contains("secret", StringComparison.OrdinalIgnoreCase) && !geminiOk.Message.Contains("secret", StringComparison.OrdinalIgnoreCase), "Gemini reminder does not include user input");
Check(!geminiOk.Title.Contains("Administrator") && !geminiOk.Message.Contains("transcript", StringComparison.OrdinalIgnoreCase), "Gemini reminder does not include transcript paths");

var geminiIde = geminiDesktop.Replace("/.gemini/antigravity/", "/.gemini/antigravity-ide/");
Check(Parse("gemini", geminiIde, out var geminiIdeOk, out _) && geminiIdeOk is { Outcome: DesktopHookOutcome.Completed }, "Gemini IDE path is treated as desktop");

var geminiCli = geminiDesktop.Replace("/.gemini/antigravity/", "/.gemini/antigravity-cli/");
Check(!Parse("gemini", geminiCli, out var geminiCliReminder, out var geminiCliReason) && geminiCliReminder is null && geminiCliReason == "cli", "Gemini CLI path is discarded");

var geminiBusy = geminiDesktop.Replace("\"fullyIdle\": true", "\"fullyIdle\": false");
Check(!Parse("gemini", geminiBusy, out _, out var busyReason) && busyReason == "not-idle", "Gemini events that are not fully idle are discarded");
Check(!Parse("gemini", """{"terminationReason":"model_stop"}""", out _, out var missingIdle) && missingIdle == "not-idle", "Gemini payload without fullyIdle is discarded");

var geminiError = geminiDesktop.Replace("\"terminationReason\": \"model_stop\"", "\"terminationReason\": \"error\"");
Check(Parse("gemini", geminiError, out var geminiFailed, out _) && geminiFailed is { Outcome: DesktopHookOutcome.Failed, Title: "Gemini · big-blue-fish-desktop-pet 未能完成" }, "Gemini desktop error is a failure reminder");
Check(geminiFailed!.AnimationId == "工作状态-垂头叹气冒汗" && geminiFailed.Message == "Gemini 在图形界面里没能做完这一轮。使用的是 gemini-3.6-flash-medium。", "Gemini failure reminder plays the sigh clip by Id and is not worded as 已完成");

var lookalike = geminiDesktop.Replace(
    "C:/Users/Administrator/.gemini/antigravity/brain/ec33ebf9-0cba-4100-8142-c61503f6c587/.system_generated/logs/transcript.jsonl",
    "C:/notes/my-antigravity-cli-notes/transcript.jsonl").Replace(
    "C:/Users/Administrator/.gemini/antigravity/brain/ec33ebf9-0cba-4100-8142-c61503f6c587",
    "C:/notes/my-antigravity-cli-notes");
Check(!Parse("gemini", lookalike, out _, out var lookalikeReason) && lookalikeReason == "unconfirmed-desktop", "A path segment that only contains antigravity-cli as a substring is not treated as CLI or desktop");
Check(!DesktopHookParser.HasPathSegment(@"C:\notes\my-antigravity-cli-notes\transcript.jsonl", "antigravity-cli"), "Path segment matching does not use substrings");
Check(!DesktopHookParser.HasPathSegment(@"C:\notes\antigravity-clipboard\file.jsonl", "antigravity"), "antigravity-clipboard is not the antigravity segment");

var wrappedGemini = """
{"source":"gemini","payload":{"executionNum":1,"terminationReason":"max_steps_exceeded","fullyIdle":true,"workspacePaths":["/workspace/project"],"transcriptPath":"~/.gemini/antigravity/brain/x/transcript.jsonl","artifactDirectoryPath":"~/.gemini/antigravity/brain/x"},"env":{"CURSOR_USER_EMAIL":"hidden@example.com"}}
""";
Check(Parse("ignored", wrappedGemini, out var wrapped, out _) && wrapped is { Source: DesktopHookSource.Gemini, Outcome: DesktopHookOutcome.Failed, ProjectName: "project" }, "Wrapper JSON uses the inner source and payload, and max_steps_exceeded is not treated as completed");
Check(!wrapped!.Title.Contains('@') && !wrapped.Message.Contains('@'), "Forbidden email env is not copied into the reminder");

var cursorCompleted = """
{"status":"completed","conversation_id":"c1","workspace_roots":["F:/github/big-blue-fish-desktop-pet"],"user_email":"hidden@example.com","transcript_path":"C:/Users/Administrator/.cursor/projects/pet/transcript.jsonl","hook_event_name":"stop"}
""";
Check(Parse("cursor", cursorCompleted, out var cursorReminder, out var cursorReason) && cursorReason == "" && cursorReminder is { Source: DesktopHookSource.Cursor, Outcome: DesktopHookOutcome.Completed, ProjectName: "big-blue-fish-desktop-pet" }, "Cursor completed official hooks are accepted even without a desktop field");
Check(cursorReminder!.Title == "Cursor · big-blue-fish-desktop-pet 已完成" && cursorReminder.Message == "Cursor 这一轮做完了。" && cursorReminder.AnimationId == "工作状态-雀跃庆祝", "Cursor completed uses the agreed wording and celebration clip");
Check(!cursorReminder.Title.Contains("hidden", StringComparison.OrdinalIgnoreCase) && !cursorReminder.Message.Contains("hidden", StringComparison.OrdinalIgnoreCase) && !cursorReminder.Title.Contains('@') && !cursorReminder.Message.Contains("transcript", StringComparison.OrdinalIgnoreCase), "Cursor reminder does not include email or transcript paths");
Check(Parse("cursor", cursorCompleted.Replace("completed", "error"), out var cursorFailed, out _) && cursorFailed is { Outcome: DesktopHookOutcome.Failed, AnimationId: "工作状态-垂头叹气冒汗" } && cursorFailed.Title.EndsWith("未能完成"), "Cursor error is a failure reminder");
Check(Parse("cursor", cursorCompleted.Replace("completed", "aborted"), out var cursorAborted, out _) && cursorAborted is { Outcome: DesktopHookOutcome.Cancelled, AnimationId: "点击回应-害羞惊讶" } && cursorAborted.Title.EndsWith("已取消"), "Cursor aborted is a cancellation reminder");
Check(!Parse("cursor", """{"status":"running","user_email":"hidden@example.com"}""", out _, out var cursorStatus) && cursorStatus == "invalid-status", "Cursor payload with an unknown status is discarded first");

var cursorEnv = new Dictionary<string, string?>
{
    ["CURSOR_PROJECT_DIR"] = @"F:\github\big-blue-fish-desktop-pet",
    ["CURSOR_USER_EMAIL"] = "hidden@example.com",
    ["CURSOR_VERSION"] = "2.0.0"
};
Check(Parse("cursor", cursorCompleted, out var cursorWithEnv, out var cursorEnvReason, cursorEnv) && cursorEnvReason == "" && cursorWithEnv is { ProjectName: "big-blue-fish-desktop-pet" }, "Cursor official environment variables are not required to accept the event");
Check(!cursorWithEnv!.Title.Contains('@') && !cursorWithEnv.Message.Contains("hidden"), "Cursor env values are not copied into the reminder");

var built = DesktopHookParser.Build(DesktopHookSource.Cursor, DesktopHookOutcome.Cancelled, "big-blue-fish-desktop-pet");
Check(built.Title == "Cursor · big-blue-fish-desktop-pet 已取消" && built.Message == "Cursor 这一轮取消了。", "Cancelled wording is not treated as a failure");
Check(built.AnimationId == "点击回应-害羞惊讶", "Cancelled reminder plays the shy-surprise clip");
Check(!built.Title.Contains('@') && !built.Message.Contains("hidden"), "Built reminders never include an email");

var codexStop = """
{"session_id":"s1","transcript_path":"C:/Users/Administrator/.codex/sessions/s1.jsonl","cwd":"F:/github/big-blue-fish-desktop-pet","hook_event_name":"Stop","turn_id":"t1","stop_hook_active":true,"last_assistant_message":"secret answer"}
""";
Check(Parse("codex", codexStop, out var codexReminder, out var codexReason) && codexReason == "" && codexReminder is { Source: DesktopHookSource.Codex, Outcome: DesktopHookOutcome.Ended, ProjectName: "big-blue-fish-desktop-pet" }, "Codex Stop official hooks are accepted even without a desktop field");
Check(codexReminder!.Title == "Codex · big-blue-fish-desktop-pet 结束了" && codexReminder.Message == "Codex 这一轮结束了。" && codexReminder.AnimationId == "工作状态-清点归档", "Codex Stop uses 结束了 and the archive clip");
Check(!codexReminder.Title.Contains("secret", StringComparison.OrdinalIgnoreCase) && !codexReminder.Message.Contains("secret", StringComparison.OrdinalIgnoreCase) && !codexReminder.Message.Contains("transcript", StringComparison.OrdinalIgnoreCase), "Codex reminder does not include assistant text or transcript paths");
var codexInterrupt = codexStop.Replace("Stop", "Interrupt");
Check(Parse("codex", codexInterrupt, out var codexInterrupted, out _) && codexInterrupted is { Outcome: DesktopHookOutcome.Interrupted, AnimationId: "点击回应-傲娇生气" } && codexInterrupted.Title.EndsWith("被停下了"), "Codex Interrupt uses 被停下了");
Check(!Parse("codex", codexStop.Replace("Stop", "UserPromptSubmit"), out _, out var codexOther) && codexOther == "invalid-event", "Unrelated Codex hook events are discarded");

var existingCursor = """
{
  "version": 1,
  "hooks": {
    "sessionStart": [ { "command": "node F:/desktopPet/hook-bridge/cursor-hook.js sessionStart", "timeout": 3 } ],
    "stop": [ { "command": "node F:/desktopPet/hook-bridge/cursor-hook.js stop", "timeout": 3 } ]
  }
}
""";
var script = @"C:\Users\Administrator\AppData\Local\BigBlueFish\desktop-hooks\Send-DesktopHook.ps1";
Check(DesktopHookConfigInstaller.TryMergeCursor(existingCursor, script, out var cursorMerged, out var cursorMergeStatus) && cursorMergeStatus == "updated", "Cursor hooks.json gains a stop command");
var cursorNode = JsonNode.Parse(cursorMerged)!.AsObject();
var stop = cursorNode["hooks"]!["stop"]!.AsArray();
Check(stop.Count == 2, "Existing Cursor stop command is kept");
Check(stop[0]!["command"]!.GetValue<string>() == "node F:/desktopPet/hook-bridge/cursor-hook.js stop", "The desktopPet Cursor stop entry is not rewritten");
Check(DesktopHookConfigInstaller.IsOurCommand(stop[1]!["command"]!.GetValue<string>()) && stop[1]!["command"]!.GetValue<string>()!.Contains("-Source cursor"), "The new Cursor stop command points at the fish script");
Check(DesktopHookConfigInstaller.TryMergeCursor(cursorMerged, script, out var cursorAgain, out var cursorAgainStatus) && cursorAgainStatus == "unchanged" && cursorAgain == cursorMerged, "A second Cursor merge does not duplicate or rewrite the file");
Check(!cursorMerged.Contains("27182", StringComparison.Ordinal), "Cursor merge does not mention the old hook-bridge port");

var broken = "{ not json";
Check(!DesktopHookConfigInstaller.TryMergeCursor(broken, script, out var brokenOut, out var brokenStatus) && brokenStatus == "invalid-existing" && brokenOut == broken, "Invalid Cursor hooks.json is left untouched");

Check(DesktopHookConfigInstaller.TryMergeCodex(null, script, out var codexCreated, out var codexCreatedStatus) && codexCreatedStatus == "created", "Missing Codex hooks.json is created");
Check(codexCreated.Contains("-Source codex") && codexCreated.Contains("Stop") && codexCreated.Contains("Interrupt") && !codexCreated.Contains("notify", StringComparison.OrdinalIgnoreCase), "Codex hooks.json installs Stop and Interrupt and does not mention notify");
var existingCodex = """
{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"other.exe","timeout":10}]}],"UserPromptSubmit":[{"hooks":[{"type":"command","command":"keep.exe"}]}]}}
""";
Check(DesktopHookConfigInstaller.TryMergeCodex(existingCodex, script, out var codexMerged, out _) , "Existing Codex hooks.json can be merged");
var codexNode = JsonNode.Parse(codexMerged)!.AsObject();
Check(codexNode["hooks"]!["Stop"]!.AsArray().Count == 2, "Existing Codex Stop handlers are kept");
Check(codexNode["hooks"]!["Interrupt"]!.AsArray().Count == 1 && DesktopHookConfigInstaller.IsOurCommand(codexNode["hooks"]!["Interrupt"]!.AsArray()[0]!["hooks"]!.AsArray()[0]!["command"]!.GetValue<string>()), "Codex Interrupt hook is added without rewriting other events");
Check(codexNode["hooks"]!["UserPromptSubmit"]!.AsArray()[0]!["hooks"]!.AsArray()[0]!["command"]!.GetValue<string>() == "keep.exe", "Unrelated Codex hooks are preserved");
Check(DesktopHookConfigInstaller.TryMergeCodex(codexMerged, script, out var codexAgain, out var codexAgainStatus) && codexAgainStatus == "unchanged", "A second Codex merge does not duplicate Stop or Interrupt");

Check(DesktopHookConfigInstaller.TryMergeGemini(null, script, out var geminiCreated, out var geminiCreatedStatus) && geminiCreatedStatus == "created", "Missing Gemini hooks.json is created");
Check(geminiCreated.Contains("big-blue-fish-desktop-reminder") && geminiCreated.Contains("-Source gemini"), "Gemini hook uses a stable definition name");
var existingGemini = """
{"safety-gate":{"enabled":false,"PreToolUse":[{"matcher":"run_command","hooks":[{"command":"./scripts/safety-check.sh"}]}]}}
""";
Check(DesktopHookConfigInstaller.TryMergeGemini(existingGemini, script, out var geminiMerged, out _), "Existing Gemini hooks.json can be merged");
var geminiNode = JsonNode.Parse(geminiMerged)!.AsObject();
Check(geminiNode["safety-gate"]!["enabled"]!.GetValue<bool>() == false, "Unrelated Gemini hook definitions are preserved");
Check(DesktopHookConfigInstaller.TryMergeGemini(geminiMerged, script, out _, out var geminiAgainStatus) && geminiAgainStatus == "unchanged", "A second Gemini merge does not duplicate the Stop handler");

var command = DesktopHookConfigInstaller.BuildCommand(script, "cursor");
Check(command.Contains(script, StringComparison.OrdinalIgnoreCase) && command.Contains("-Source cursor"), "Hook command invokes the installed script");

var geminiNoTool = geminiDesktop.Replace("\"terminationReason\": \"model_stop\"", "\"terminationReason\": \"NO_TOOL_CALL\"");
Check(Parse("gemini", geminiNoTool, out var noTool, out _) && noTool is { Outcome: DesktopHookOutcome.Completed }, "Gemini NO_TOOL_CALL is a normal desktop completion");
var geminiCanceled = geminiDesktop.Replace("\"terminationReason\": \"model_stop\"", "\"terminationReason\": \"USER_CANCELED\"");
Check(Parse("gemini", geminiCanceled, out var canceled, out _) && canceled is { Outcome: DesktopHookOutcome.Cancelled } && canceled.Title.EndsWith("已取消"), "Gemini USER_CANCELED is a cancellation, not a completion");
var geminiMax = geminiDesktop.Replace("\"terminationReason\": \"model_stop\"", "\"terminationReason\": \"MAX_INVOCATIONS\"");
Check(Parse("gemini", geminiMax, out var maxInv, out _) && maxInv is { Outcome: DesktopHookOutcome.Failed }, "Gemini MAX_INVOCATIONS is not treated as completed");
Check(DesktopHookParser.GeminiOutcome("max_steps_exceeded") == DesktopHookOutcome.Failed, "Public max_steps_exceeded alias is a failure");
Check(DesktopHookParser.GeminiOutcome("EXECUTOR_TERMINATION_REASON_NO_TOOL_CALL") == DesktopHookOutcome.Completed, "Prefixed official reason names are normalized");
Check(canceled!.AnimationId == "点击回应-害羞惊讶" && !canceled.Title.Contains("已完成"), "Gemini cancellation plays the shy-surprise clip and is not worded as 已完成");
Check(DesktopHookParser.CursorOutcome("completed") == DesktopHookOutcome.Completed, "Cursor completed maps to completed wording");
Check(DesktopHookParser.CursorOutcome("aborted") == DesktopHookOutcome.Cancelled, "Cursor aborted maps to cancelled wording");
Check(DesktopHookParser.CursorOutcome("error") == DesktopHookOutcome.Failed, "Cursor error maps to failed wording");
Check(DesktopHookParser.CodexOutcome("Stop") == DesktopHookOutcome.Ended && DesktopHookParser.ResultPhrase(DesktopHookOutcome.Ended) == "结束了", "Codex Stop says 结束了, not 已完成");
Check(DesktopHookParser.CodexOutcome("Interrupt") == DesktopHookOutcome.Interrupted && DesktopHookParser.ResultPhrase(DesktopHookOutcome.Interrupted) == "被停下了", "Codex Interrupt says 被停下了");
Check(DesktopHookParser.CodexOutcome("unknown") == DesktopHookOutcome.Ended, "Unknown Codex hook names do not fall through to 已完成");
Check(DesktopHookParser.AnimationIdFor(DesktopHookOutcome.Failed) == "工作状态-垂头叹气冒汗", "Failure animation is the disabled sigh clip, selected by Id");
Check(DesktopHookParser.AnimationIdFor(DesktopHookOutcome.Ended) == "工作状态-清点归档", "Ended animation is the archive clip");
Check(DesktopHookParser.AnimationIdFor(DesktopHookOutcome.Interrupted) == "点击回应-傲娇生气", "Interrupted animation is the tsundere clip");
Check(DesktopHookParser.SanitizeModelName("ok-model") == "ok-model", "Plain model names are kept");
Check(DesktopHookParser.SanitizeModelName("a@b") is null && DesktopHookParser.SanitizeModelName("a/b") is null && DesktopHookParser.SanitizeModelName(@"C:\x") is null && DesktopHookParser.SanitizeModelName("transcript.json") is null, "Model names that look like emails, paths, or transcripts are dropped");
Check(DesktopHookParser.SanitizeModelName(new string('m', 41))!.Length == 40, "Model names longer than 40 characters are truncated");
var ended = DesktopHookParser.Build(DesktopHookSource.Codex, DesktopHookOutcome.Ended, "proj");
Check(ended.Title == "Codex · proj 结束了" && ended.Message == "Codex 这一轮结束了。" && !ended.Title.Contains("已完成") && !ended.Message.Contains("已完成"), "Codex ended wording is not 已完成");
var interrupted = DesktopHookParser.Build(DesktopHookSource.Codex, DesktopHookOutcome.Interrupted, null);
Check(interrupted.Title == "Codex 被停下了" && interrupted.Message == "Codex 这一轮被停下了。" && interrupted.AnimationId == "点击回应-傲娇生气", "Interrupted title works without a project name");

Check(cursorReminder.SessionKey == new TaskNoticeSessionKey("c1"), "Cursor uses the official conversation_id");
Check(codexReminder.SessionKey == new TaskNoticeSessionKey("s1", "t1"), "Codex keeps the session_id and turn_id");
Check(geminiOk.SessionKey == null, "Gemini paths and unofficial identifiers are not stored");
Check(Parse("cursor", """{"status":"completed","conversation_id":42}""", out var noCursorId, out _) &&
    noCursorId!.SessionKey == null, "A non-string Cursor conversation ID is ignored");
Check(Parse("codex", """{"hook_event_name":"Stop","session_id":"  ","turn_id":"t1"}""", out var noCodexId, out _) &&
    noCodexId!.SessionKey == null, "A Codex turn alone is not a session key");
Check(Parse("codex", """{"hook_event_name":"Stop","session_id":"s1","turn_id":false}""", out var noTurnId, out _) &&
    noTurnId!.SessionKey == new TaskNoticeSessionKey("s1"), "A non-string Codex turn is ignored");

var delivered = new System.Collections.Concurrent.ConcurrentBag<DesktopHookReminder>();
using (var server = DesktopHookServer.Start(delivered.Add))
{
    Check(Equals(server.BoundAddress, System.Net.IPAddress.Loopback) && server.Url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal), "Receive socket is bound only to 127.0.0.1");
    using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(2) };

    System.Net.Http.HttpResponseMessage Post(string url, string? token, string json)
    {
        var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, url);
        if (token != null)
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        request.Content = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
        return client.Send(request);
    }

    string Wrap(string source, string payloadJson) =>
        string.Concat("{\"source\":\"", source, "\",\"payload\":", payloadJson, "}");

    var denied = Post(server.Url, "wrong-token", Wrap("gemini", geminiDesktop));
    Check((int)denied.StatusCode == 401 && delivered.IsEmpty, "Loopback server rejects a bad bearer token");
    var cli = Post(server.Url, server.Token, Wrap("gemini", geminiCli));
    Check((int)cli.StatusCode == 204 && delivered.IsEmpty, "Gemini CLI events cannot reach the history callback");
    var invalid = Post(server.Url, server.Token, Wrap("cursor", """{"status":"running"}"""));
    Check((int)invalid.StatusCode == 204 && delivered.IsEmpty, "Invalid payloads cannot reach the history callback");
    var ok = Post(server.Url, server.Token, Wrap("gemini", geminiDesktop));
    Check((int)ok.StatusCode == 204 && delivered.Count == 1 && delivered.Single().Source == DesktopHookSource.Gemini, "Loopback server accepts a confirmed Gemini desktop event");
    var cursorOk = Post(server.Url, server.Token, Wrap("cursor", cursorCompleted));
    Check((int)cursorOk.StatusCode == 204 && delivered.Count == 2 && delivered.Any(item => item.Source == DesktopHookSource.Cursor && item.Outcome == DesktopHookOutcome.Completed), "Loopback server accepts a Cursor official hook event");
    var codexOk = Post(server.Url, server.Token, Wrap("codex", codexStop));
    Check((int)codexOk.StatusCode == 204 && delivered.Count == 3 && delivered.Any(item => item.Source == DesktopHookSource.Codex && item.Outcome == DesktopHookOutcome.Ended), "Loopback server accepts a Codex Stop event");
}


var directory = Path.Combine(Path.GetTempPath(), "fish-task-notices-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var path = Path.Combine(directory, "notices.json");
    var now = new DateTimeOffset(2026, 11, 26, 16, 51, 0, TimeSpan.FromHours(8));
    var paired = new TaskNoticeStore(path + ".paired", () => now);
    Check(paired.Enqueue("Codex","test","已完成",TaskNoticeSourceKind.OfficialHook,new("s","t")), "first hook");
    Check(!paired.Enqueue(TaskNoticeStore.McpTool,"title","已完成",TaskNoticeSourceKind.McpNotifyTask,new("s","t"),"Codex","1","detail")
        && paired.Items.Single().Summary == "detail", "explicit cross-channel match");
    Check(paired.Enqueue(TaskNoticeStore.McpTool,"title","已完成",TaskNoticeSourceKind.McpNotifyTask,new("s"),"Codex","2"), "session alone insufficient");
    var history = new TaskNoticeStore(path+".history",()=>now);
    var work = new AgentTaskStore(path+".active",history,()=>now);
    var key = new TaskNoticeSessionKey("codex-session","turn");
    Check(work.Report("Codex","one","first","running",session:key,message:"secret").Accepted &&
        !File.ReadAllText(path+".active").Contains("secret"), "volatile summary");
    work.Report("Codex","two","second","running");
    Check(work.Active.Count == 2 && history.Items.Count == 0,"concurrent work without notices");
    Check(work.Report("Codex","one","first","waiting_user").Notify &&
        !work.Report("Codex","one","first","waiting_user").Notify, "one waiting notification");
    Check(work.FinishHook("Codex","project","已完成",key,null) && work.Active.Single().Id == "two" &&
        history.Items.Count(x => !x.Read) == 1, "hook closes matching task and resolves waiting");
    Check(!work.Report("Codex","one","first","running").Accepted, "terminal is final");
    now = now.AddMinutes(31);
    Check(work.Expire() && work.Active.Single().Status == "unknown","timeout unknown");
    work.Report("Codex","two","second","running");
    work = new AgentTaskStore(path+".active",history,()=>now);
    Check(work.Active.Single().Status == "unknown","restart unknown");
    var other = new TaskNoticeSessionKey("other","second");
    work.Report("Codex","two","second","failed",session:other);
    Check(!work.FinishHook("Codex","other","未能完成",other,null) && work.Active.Count == 0, "MCP before hook");
    Check(work.Report("Cursor","two","cursor","running").Accepted, "source namespace");
    Check(work.FinishHook("Cursor","other","已完成",null,null) && work.Active.Count == 1, "uncorrelated hook stays separate");
    Check(!work.Report("Cursor","two","cursor","cancelled",notify:false).Notify && history.Items[0].Read,"disabled notifications silent");
    var sharedTurn = new TaskNoticeSessionKey("common","round");
    work.Report("Codex","child1","one","running",session:sharedTurn);
    work.Report("Codex","child2","two","running",session:sharedTurn);
    work.FinishHook("Codex","project","已完成",sharedTurn,null);
    Check(work.Active.Count == 2 && work.Report("Codex","child1","one","running").Accepted, "ambiguous hook leaves both tasks active");
    work = new AgentTaskStore(path+".active",history,()=>now);
    Check(work.Active.Count == 2 && work.Active.All(t => t.Status == "unknown"), "ambiguous hook remains separate after restart");
    now = now.AddMinutes(-31);
    var notices = new TaskNoticeStore(path, () => now);
    notices.SaveHookConfigs(new() { ["Cursor"] = "已创建。", ["Codex"] = "无需改动。", ["Gemini"] = "写入失败。" });
    Check(notices.HookConfig("Cursor") == "已创建。" && notices.EventStatus("Cursor") == "尚未收到过事件",
        "Writing configuration is independent of receiving an event");
    foreach (var reminder in delivered.Where(item => item.Source != DesktopHookSource.Gemini))
        notices.Enqueue(DesktopHookParser.AppName(reminder.Source), reminder.ProjectName,
            DesktopHookParser.ResultPhrase(reminder.Outcome), TaskNoticeSourceKind.OfficialHook, reminder.SessionKey);
    Check(notices.LastReceived("Gemini") == null && notices.LastReceived("Cursor") == now &&
        notices.LastReceived("Codex") == now && notices.EventStatus("Codex").StartsWith("最近一次："), "Event status only follows an enqueued event");

    var first = notices.Items.Single(item => item.Tool == "Cursor");
    var second = notices.Items.Single(item => item.Tool == "Codex");
    var queue = new TaskNoticeQueue();
    queue.Project(notices.Items, _ => true, false);
    Check(queue.Visible.Count == 2 && queue.Visible.All(item => !item.Read && !item.DismissedFromOverlay),
        "New events are unread and projected");
    Check(first.CreatedAt.Offset == TimeSpan.Zero && first.CreatedAt == now && TaskNotice.LocalTime(first.CreatedAt).EndsWith(now.ToLocalTime().ToString("HH:mm")),
        "Timestamps are stored in UTC and rendered in local time");
    notices.MarkRead(second.Id, dismiss: true);
    queue.Project(notices.Items, _ => true, false);
    Check(queue.Visible.Single().Id == first.Id && notices.Items.Single(item => item.Id == second.Id) is { Read: true, DismissedFromOverlay: true },
        "Clicking a single card marks it read and dismisses it without deleting it");

    now = now.AddSeconds(2);
    Check(!notices.Enqueue("Cursor", "different project", first.Status, TaskNoticeSourceKind.OfficialHook, first.SessionKey) &&
        notices.LastReceived("Cursor") == first.CreatedAt, "Duplicate official events do not create a new row or update the enqueue time");
    Check(notices.Enqueue("Cursor", first.ProjectName, "已取消", TaskNoticeSourceKind.OfficialHook, first.SessionKey),
        "A different status is a distinct official event");
    Check(notices.Enqueue("Codex", second.ProjectName, second.Status, TaskNoticeSourceKind.OfficialHook, new("s1", "t2")),
        "Codex keeps different turns in a session as distinct events");
    Check(notices.Enqueue("Cursor", first.ProjectName, first.Status, TaskNoticeSourceKind.OfficialHook) &&
        notices.Enqueue("Cursor", first.ProjectName, first.Status, TaskNoticeSourceKind.OfficialHook),
        "Events without a session key are never combined by project");
    Check(notices.Enqueue(TaskNoticeStore.McpTool, "alpha", "已完成", TaskNoticeSourceKind.McpNotifyTask, new("unsupplied")) &&
        notices.Items[0] is { Tool: "任务", SessionKey: null, SourceKind: TaskNoticeSourceKind.McpNotifyTask },
        "MCP uses the task label and no session key");

    now = now.AddSeconds(11);
    Check(notices.Enqueue("Cursor", first.ProjectName, first.Status, TaskNoticeSourceKind.OfficialHook, first.SessionKey),
        "A repeat outside the short window creates a new event");
    for (var i = 0; i < 8; i++)
        notices.Enqueue("Cursor", "p" + i, "已完成", TaskNoticeSourceKind.OfficialHook);
    queue.Project(notices.Items, _ => true, false);
    Check(queue.Visible.Count == TaskNoticeQueue.VisibleLimit && queue.Visible[0].ProjectName == "p7",
        "The projection shows the newest eight cards");
    var next = notices.Items[8].Id;
    notices.MarkRead(queue.Visible[0].Id, dismiss: true);
    queue.Project(notices.Items, _ => true, false);
    Check(queue.Visible[7].Id == next, "Clicking a visible card reveals the next unread card");

    notices = new TaskNoticeStore(path, () => now);
    queue.Project(notices.Items, _ => true, false);
    Check(queue.Visible.Count == 8 && queue.Visible[0].ProjectName == "p6" &&
        notices.Items.Single(item => item.Id == second.Id).Read, "Restart projects only unread, undismissed records");
    Check(File.Exists(path + ".bak") && notices.LastReceived("Codex") != null &&
        notices.HookConfig("Codex") == "无需改动。" && notices.EventStatus("Gemini") == "尚未收到过事件",
        "Atomic backup, configuration, and last event status survive restart independently");
    queue.Project(notices.Items, tool => tool != "Cursor", false);
    Check(queue.Visible.All(item => item.Tool != "Cursor") && notices.Items.Any(item => item.Tool == "Cursor"),
        "Disabling a tool hides its cards and preserves history");
    queue.Project(notices.Items, _ => true, true);
    Check(queue.Visible.Count == 0 && notices.Items.Any(item => !item.Read), "Muting hides cards while keeping unread records");
    var offOverlay = notices.Items.First(item => !item.Read);
    notices.MarkRead(offOverlay.Id, dismiss: false);
    Check(notices.Items.First(item => item.Id == offOverlay.Id) is { Read: true, DismissedFromOverlay: false },
        "Reading an inbox row without a visible card records only the read state");
    queue.Project(notices.Items, _ => true, false);
    var visible = queue.Visible.Select(item => item.Id).ToArray();
    var count = notices.Items.Count;
    notices.MarkAllRead(visible);
    notices = new TaskNoticeStore(path, () => now);
    queue.Project(notices.Items, _ => true, false);
    Check(queue.Visible.Count == 0 && notices.Items.Count == count && notices.Items.All(item => item.Read) &&
        notices.Items.Where(item => visible.Contains(item.Id)).All(item => item.DismissedFromOverlay), "Mark all read keeps history and dismisses visible cards across restart");

    File.WriteAllText(path, "{ unreadable history");
    notices = new TaskNoticeStore(path, () => now);
    Check(!File.Exists(path) && File.ReadAllText(Directory.GetFiles(directory, "notices.json.unreadable-*").Single()) == "{ unreadable history" &&
        notices.Items.Count == count, "An unreadable primary is moved aside and history is recovered from backup");
    Directory.CreateDirectory(path + ".tmp");
    try
    {
        notices.Enqueue("Gemini", "write failure", "未能完成", TaskNoticeSourceKind.OfficialHook);
        Check(false, "An unusable temp path must fail the write");
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        Check(notices.Items.Count == count && notices.LastReceived("Gemini") == null,
            "A failed save leaves history and event status unchanged");
    }
    Directory.Delete(path + ".tmp");
    for (var i = 0; i <= TaskNoticeStore.HistoryLimit; i++)
        notices.Enqueue("Cursor", "limit-" + i, "已完成", TaskNoticeSourceKind.OfficialHook);
    Check(notices.Items.Count == TaskNoticeStore.HistoryLimit && notices.Items[0].ProjectName == "limit-500" &&
        notices.Items[^1].ProjectName == "limit-1" && notices.LastReceived("Codex") != null,
        "History evicts oldest entries while retaining the last event time per tool");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
Check(TaskNoticeQueue.ShouldShowOverlay(false, false) && TaskNoticeQueue.ShouldShowOverlay(false, true), "Cards show when no other app is fullscreen");
Check(!TaskNoticeQueue.ShouldShowOverlay(true, false), "Cards are hidden during fullscreen unless the option is on");
Check(TaskNoticeQueue.ShouldShowOverlay(true, true), "Cards can stay visible during fullscreen when the option is on");

Console.WriteLine($"Desktop hook verification passed, {checks} checks.");

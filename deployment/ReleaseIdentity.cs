using System;
using System.Linq;
using System.Reflection;

namespace BigBlueFish.Deployment;

internal static class ReleaseIdentity
{
    private static string Get(string key) => typeof(ReleaseIdentity).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(x => x.Key == key)?.Value ?? "未知";
    internal static string Repository => Get("RepositoryUrl");
    internal static string Upstream => Get("UpstreamUrl");
    internal static string Maintainer => Get("MaintenanceAccount");
    internal static string Label => Get("MaintenanceLabel");
    internal static string Edition => Get("CompanionEdition");
    internal static string Channel => Get("UpdateChannel");
    internal static string VersionText => typeof(ReleaseIdentity).Assembly.GetName().Version!.ToString(3);
    internal static string BuildCommit => SanitizeCommit(Get("BuildCommit"));
    internal static string LatestUrl => "https://api.github.com/repos/" + new System.Uri(Repository).AbsolutePath.Trim('/') + "/releases/latest";
    internal static string Description => $"蓝色大肥鱼 {VersionText} · {Label}\n{Edition} · {Channel} · 提交 {BuildCommit}\n更新与反馈：{Repository}\n上游作者 Bai-Cute：{Upstream}";

    /// <summary>把构建时误写入的 git 报错文案收成「未知」，避免设置页展示 fatal/rev-parse 原文。</summary>
    internal static string SanitizeCommit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "未知";
        var text = value.Trim();
        if (text.StartsWith("fatal:", StringComparison.OrdinalIgnoreCase)) return "未知";
        if (text.Contains("rev-parse", StringComparison.OrdinalIgnoreCase)) return "未知";
        if (text.Contains("cannot change", StringComparison.OrdinalIgnoreCase)) return "未知";
        if (text.Contains("Invalid argument", StringComparison.OrdinalIgnoreCase)) return "未知";
        if (text.IndexOfAny(['\r', '\n']) >= 0) return "未知";
        return text;
    }
}

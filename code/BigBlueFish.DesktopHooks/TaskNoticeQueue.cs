namespace BigBlueFish.DesktopHooks;

public sealed class TaskNoticeQueue
{
    public const int VisibleLimit = 8;

    public IReadOnlyList<TaskNotice> Visible { get; private set; } = [];

    public void Project(IEnumerable<TaskNotice> history, Func<string, bool> enabled, bool muted)
    {
        Visible = muted ? [] : history.Where(item => !item.Read && !item.DismissedFromOverlay && enabled(item.Tool))
            .Take(VisibleLimit).ToArray();
    }

    public static bool ShouldShowOverlay(bool otherAppFullscreen, bool showOnFullscreen) =>
        !otherAppFullscreen || showOnFullscreen;
}

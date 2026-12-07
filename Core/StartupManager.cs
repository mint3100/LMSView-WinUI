using Microsoft.Win32;
using Microsoft.Windows.AppLifecycle;

namespace LMSView;

/// Windows 시작 시 자동 실행.
///  - 패키지 버전: 매니페스트의 StartupTask (작업 관리자 → 시작 앱에 표시, 사용자가 거기서 끌 수도 있다)
///  - 실행 파일 버전: HKCU\...\Run 에 `"LMSView.exe" --startup`
/// 시작 방식(설정 키 startupMode): "window" = 창 띄우기, "tray" = 트레이 아이콘만 (창 숨김)
public static class StartupManager
{
    public const string Argument = "--startup";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LMSView";
    private const string TaskId = "LMSViewStartup";

    /// 이번 실행이 Windows 시작(로그인) 때 자동으로 된 것인지
    public static bool LaunchedAtStartup(string[] args)
    {
        if (args.Contains(Argument)) return true;
        try { return AppInstance.GetCurrent().GetActivatedEventArgs().Kind == ExtendedActivationKind.StartupTask; }
        catch { return false; }
    }

    /// 자동 실행 때 창을 숨기고 트레이로만 시작할지
    public static bool StartInTray => AppSettings.GetString("startupMode") == "tray";

    public sealed record State(bool Enabled, bool CanChange, string? Note);

    public static async Task<State> GetState()
    {
        if (AppInfo.IsPackaged)
        {
            try
            {
                var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
                return Describe(task.State);
            }
            catch (Exception e) { return new State(false, false, L("자동 실행 상태를 읽지 못했습니다: ") + e.Message); }
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            var value = key?.GetValue(ValueName) as string;
            if (value == null) return new State(false, true, null);
            // 앱 폴더를 옮겼으면 예전 경로가 남아 있을 수 있다 → 켤 때 다시 쓴다.
            var current = Command();
            return new State(true, true, string.Equals(value, current, StringComparison.OrdinalIgnoreCase) ? null : L("등록된 경로가 지금 실행 파일과 다릅니다. 다시 켜면 고쳐집니다."));
        }
        catch (Exception e) { return new State(false, false, L("자동 실행 상태를 읽지 못했습니다: ") + e.Message); }
    }

    /// 켜기/끄기. 바뀐 뒤의 상태를 돌려준다.
    public static async Task<State> SetEnabled(bool on)
    {
        if (AppInfo.IsPackaged)
        {
            try
            {
                var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
                if (on) return Describe(await task.RequestEnableAsync());
                task.Disable();
                return Describe(task.State);
            }
            catch (Exception e) { return new State(false, false, L("자동 실행을 바꾸지 못했습니다: ") + e.Message); }
        }
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (on) key.SetValue(ValueName, Command());
            else key.DeleteValue(ValueName, false);
        }
        catch (Exception e) { return new State(!on, true, L("자동 실행을 바꾸지 못했습니다: ") + e.Message); }
        return await GetState();
    }

    private static string Command() => $"\"{Environment.ProcessPath ?? "LMSView.exe"}\" {Argument}";

    private static State Describe(Windows.ApplicationModel.StartupTaskState s) => s switch
    {
        Windows.ApplicationModel.StartupTaskState.Enabled => new State(true, true, null),
        Windows.ApplicationModel.StartupTaskState.EnabledByPolicy => new State(true, false, L("조직 정책으로 켜져 있습니다.")),
        Windows.ApplicationModel.StartupTaskState.DisabledByPolicy => new State(false, false, L("조직 정책으로 꺼져 있습니다.")),
        Windows.ApplicationModel.StartupTaskState.DisabledByUser => new State(false, false,
            L("작업 관리자 → 시작 앱에서 꺼져 있어 여기서 켤 수 없습니다. 작업 관리자에서 'LMS View' 를 [사용] 으로 바꿔 주세요.")),
        _ => new State(false, true, null),
    };
}

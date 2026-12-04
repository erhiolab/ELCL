namespace ErhioLab.Craft.Launcher.Settings;

/// <summary>保存在本机独立文件中的用户选择, 不参与配置导入导出.</summary>
internal sealed record LauncherConsent(int AgreementRevision = 0, bool? AnalyticsAllowed = null)
{
    // 协议内容的修订编号独立于启动器版本. 同意时记录两者.
    internal const int CurrentAgreementRevision = 2;
    public string? AcceptedLauncherVersion { get; init; }
    public bool DailyLuckDisclaimerAccepted { get; init; }

    internal LauncherConsent? Resolve(string launcherVersion, Func<bool> acceptAgreement, Func<bool> allowAnalytics)
    {
        if ((AgreementRevision != CurrentAgreementRevision || !string.Equals(AcceptedLauncherVersion, launcherVersion, StringComparison.Ordinal))
            && !acceptAgreement()) return null;

        return this with
        {
            AgreementRevision = CurrentAgreementRevision,
            AcceptedLauncherVersion = launcherVersion,
            AnalyticsAllowed = AnalyticsAllowed ?? allowAnalytics()
        };
    }
}

namespace ErhioLab.Craft.Launcher.Settings;

/// <summary>控制启动器启动后如何处理新版本.</summary>
public enum LauncherUpdateMode
{
    /// <summary>有新版本时自动下载并安装.</summary>
    Automatic,

    /// <summary>有新版本时询问用户.</summary>
    Notify,

    /// <summary>只响应手动检查.</summary>
    Disabled
}

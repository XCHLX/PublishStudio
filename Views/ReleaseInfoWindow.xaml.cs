using System.Windows;
using System.Windows.Media;
using PublishStudio.Models;

namespace PublishStudio.Views;

/// <summary>
/// 「查询发布信息」的结果窗：把内务府返回的字段按卡片排版展示。
/// 只读、不提交任何东西，标题旁的环境徽章用跟列表「发布环境」列一样的配色。
/// </summary>
public partial class ReleaseInfoWindow : Window
{
    private readonly Project _project;
    private readonly NwfRelease _release;

    /// <summary>用项目和刚查到的发布信息初始化窗口。</summary>
    /// <param name="project">查发布信息的项目。</param>
    /// <param name="release">内务府返回的发布信息。</param>
    public ReleaseInfoWindow(Project project, NwfRelease release)
    {
        InitializeComponent();

        _project = project;
        _release = release;

        ProjectText.Text = project.Name;

        // 正式环境是绿徽章（和列表一致），测试是橙的。
        EnvBadge.Background = (Brush)FindResource(release.IsProduce == true ? "ProductionBrush" : "TestBrush");
        EnvText.Text = release.IsProduce == true ? "正式环境 💥" : "测试环境";

        NameText.Text = Text(release.Name);
        SiteText.Text = Text(release.IisSiteName);
        IpText.Text = Text(release.IpAddress);
        IdText.Text = Text(project.NwfReleaseId);
    }

    /// <summary>空值统一显示破折号，免得卡片上出现空白行。</summary>
    /// <param name="value">原始值，可能为 null。</param>
    /// <returns>可显示的文本。</returns>
    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    /// <summary>把整张卡片的内容复制成多行文本，方便粘到群里或工单里。</summary>
    /// <param name="sender">事件源（这里用不到）。</param>
    /// <param name="e">事件参数（这里用不到）。</param>
    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var text = $"项目：{_project.Name}\n"
                   + $"环境：{(_release.IsProduce == true ? "正式" : "测试")}\n"
                   + $"发布名称：{Text(_release.Name)}\n"
                   + $"IIS 站点：{Text(_release.IisSiteName)}\n"
                   + $"服务器 IP：{Text(_release.IpAddress)}\n"
                   + $"发布 ID：{Text(_project.NwfReleaseId)}";

        try
        {
            Clipboard.SetText(text);
            CopyButton.Content = "已复制";
        }
        catch
        {
            // 剪贴板被别的程序占着，复制失败不影响看信息。
        }
    }
}

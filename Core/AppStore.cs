using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using PublishStudio.Models;

namespace PublishStudio.Core;

/// <summary>
/// 项目清单的读写。数据只有一份 JSON，放在 %LOCALAPPDATA%\PublishStudio\projects.json，
/// 不碰系统注册表，删掉这个文件即恢复出厂状态。
/// </summary>
public sealed class AppStore
{
    /// <summary>JSON 序列化选项：缩进 + 中文不转义，方便用户直接手改文件。</summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>数据目录（%LOCALAPPDATA%\PublishStudio）。</summary>
    public static string DataDir { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PublishStudio");

    /// <summary>项目清单文件全路径。</summary>
    public string ProjectsFile { get; } = System.IO.Path.Combine(DataDir, "projects.json");

    /// <summary>全局发布配置文件全路径。</summary>
    public string SettingsFile { get; } = System.IO.Path.Combine(DataDir, "settings.json");

    /// <summary>内存中的项目列表，界面直接绑这个集合。</summary>
    public ObservableCollection<Project> Projects { get; } = new();

    /// <summary>内存中的发布配置，设置对话框读写这一份。</summary>
    public PublishSettings Settings { get; private set; } = new();

    /// <summary>读盘。文件不存在或损坏时保持空列表，不抛异常。</summary>
    public void Load()
    {
        Projects.Clear();
        var list = ReadJson<List<Project>>(ProjectsFile);
        if (list is null) return;
        foreach (var project in list) Projects.Add(project);
    }

    /// <summary>
    /// 写盘。先写 .tmp 再替换，避免写一半断电把清单写坏。
    /// </summary>
    public void Save() => WriteJson(ProjectsFile, Projects);

    /// <summary>
    /// 读发布配置。敏感字段（接口地址、网页地址、OSS Key / 密钥）在这里解开成明文，
    /// 内存里始终是明文，只有落盘时才是密文（见 <see cref="SaveSettings"/>）。
    /// 读到老版本留下的明文会自动转成密文再存一次，不用用户手动做什么。
    /// </summary>
    public void LoadSettings()
    {
        var loaded = ReadJson<PublishSettings>(SettingsFile) ?? new PublishSettings();

        var hasPlain = false;
        loaded.ApiUrl = Reveal(loaded.ApiUrl, ref hasPlain);
        loaded.WebUrl = Reveal(loaded.WebUrl, ref hasPlain);
        loaded.OssKey = Reveal(loaded.OssKey, ref hasPlain);
        loaded.OssSecret = Reveal(loaded.OssSecret, ref hasPlain);

        Settings = loaded;

        // 老配置里是明文 → 升级后第一次启动就顺手加密，免得一直明文躺在磁盘上。
        // 写盘失败（目录只读之类）不影响启动，这次就还是明文，下次再说。
        if (hasPlain)
        {
            try { SaveSettings(); }
            catch (Exception ex) { Debug.WriteLine($"[AppStore] 加密回写 settings.json 失败: {ex.Message}"); }
        }
    }

    /// <summary>
    /// 写发布配置，写法与项目清单一致（先 .tmp 再替换）。
    /// 敏感字段先加密再序列化，所以 settings.json 里看到的是 <c>enc:v1:...</c> 密文。
    /// 注意加密的是副本，内存里那份仍然是明文，界面和发布流程不受影响。
    /// </summary>
    public void SaveSettings()
    {
        var copy = Settings.Clone();
        copy.ApiUrl = Secret.Protect(copy.ApiUrl);
        copy.WebUrl = Secret.Protect(copy.WebUrl);
        copy.OssKey = Secret.Protect(copy.OssKey);
        copy.OssSecret = Secret.Protect(copy.OssSecret);

        WriteJson(SettingsFile, copy);
    }

    /// <summary>把配置里读出来的值还原成明文，并记录这次有没有遇到「还是明文」的老配置。</summary>
    /// <param name="stored">JSON 里的原始值。</param>
    /// <param name="hasPlain">遇到过明文就置 true，用来决定要不要顺手加密存一次。</param>
    /// <returns>明文；解不开时为空串。</returns>
    private static string Reveal(string? stored, ref bool hasPlain)
    {
        if (!string.IsNullOrEmpty(stored) && !Secret.IsProtected(stored)) hasPlain = true;
        return Secret.Unprotect(stored);
    }

    /// <summary>读 JSON。文件不存在或损坏时返回 default，损坏的那份留 .broken 备份。</summary>
    /// <typeparam name="T">目标类型（<see cref="List{T}"/> 或单个配置对象）。</typeparam>
    /// <param name="file">JSON 文件全路径。</param>
    /// <returns>反序列化结果；文件不存在、读取失败或内容损坏时返回 default。</returns>
    private static T? ReadJson<T>(string file)
    {
        if (!File.Exists(file)) return default;

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), JsonOptions);
        }
        catch (Exception ex)
        {
            // 配置文件被手改坏了不该让程序打不开，留个备份再当空处理。
            var backup = file + ".broken";
            try { File.Copy(file, backup, overwrite: true); } catch { /* 备份失败也无所谓 */ }
            Debug.WriteLine($"[AppStore] 读取 {file} 失败: {ex.Message}");
            return default;
        }
    }

    /// <summary>写 JSON：先写 .tmp 再替换，避免写一半断电把文件写坏。</summary>
    /// <typeparam name="T">要序列化的类型。</typeparam>
    /// <param name="file">目标文件全路径。</param>
    /// <param name="value">要写入的对象，按 <see cref="JsonOptions"/> 缩进、中文不转义。</param>
    private static void WriteJson<T>(string file, T value)
    {
        Directory.CreateDirectory(DataDir);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions));
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>
    /// 把用户选的路径统一成目录：选了 .csproj / .sln / package.json 就往上取一级目录。
    /// </summary>
    /// <param name="path">用户选的文件或目录路径。</param>
    /// <returns>目录路径（不带结尾分隔符）；入参为空时返回空串。</returns>
    public static string ResolveFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        return File.Exists(path)
            ? System.IO.Path.GetDirectoryName(path) ?? path
            : path.TrimEnd('\\', '/');
    }

    /// <summary>用资源管理器打开目录或选中文件。路径不存在时什么都不做。</summary>
    /// <param name="path">要打开的目录，或要在资源管理器里选中的文件。</param>
    public static void OpenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            else if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{path}\"", UseShellExecute = true });
            }
        }
        catch
        {
            // 资源管理器起不来不影响主流程。
        }
    }

    /// <summary>
    /// 用 VS Code 打开项目目录；已经有窗口开着这个目录就最大化前置，不再新开一个。
    /// 没装 VS Code 时静默失败。
    /// </summary>
    /// <param name="folder">要打开的项目目录；不存在就不动作。</param>
    public static void OpenInVsCode(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;

        if (TryActivateVsCode(folder)) return;

        try
        {
            Process.Start(new ProcessStartInfo { FileName = "code", Arguments = $"\"{folder}\"", UseShellExecute = true });
        }
        catch
        {
            // 没装 code 命令就忽略。
        }
    }

    /// <summary>
    /// 用 Visual Studio 打开项目所属的解决方案：从项目目录往上最多找 6 层，取最近的 <c>.sln</c> / <c>.slnx</c>；
    /// 一个都没有就退而打开项目目录里的 <c>.csproj</c>，再没有就返回 false，由调用方提示。
    /// </summary>
    /// <param name="folder">项目目录；不存在直接返回 false。</param>
    /// <returns>成功拉起了 Visual Studio 返回 true。</returns>
    public static bool OpenInVisualStudio(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;

        var target = FindSolution(folder) ?? FindProjectFile(folder);
        if (target is null) return false;

        // 已经开着就别开第二个：VS 标题是「解决方案名 - Microsoft Visual Studio」，按它匹配。
        if (TryActivateOpenSolution(target)) return true;

        try
        {
            var devenv = FindDevEnv();

            // 找得到 devenv.exe 就直接拉它，免得 .sln 关联被 Rider / VS Code 抢走；
            // 找不到就走文件关联，让系统决定。
            Process.Start(devenv is null
                ? new ProcessStartInfo { FileName = target, UseShellExecute = true }
                : new ProcessStartInfo { FileName = devenv, Arguments = $"\"{target}\"", UseShellExecute = true });

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 看有没有 devenv 实例已经打开了这个解决方案文件：遍历 devenv 进程，
    /// 主窗口标题里同时出现「解决方案名」和「Visual Studio」就算命中，然后最大化前置。
    /// 标题里带的是解决方案名（不带扩展名），所以同名解决方案理论上会误判——优先挑标题以
    /// 「名字 - 」开头的那个；正常项目名足够唯一，不值得为此上 ROT / DTE。
    /// </summary>
    /// <param name="target">解决方案或项目文件路径。</param>
    /// <returns>找到并激活了返回 true；没找到返回 false。</returns>
    private static bool TryActivateOpenSolution(string target)
        => ActivateWindow(FindWindowByTitle(
            "devenv", System.IO.Path.GetFileNameWithoutExtension(target), "Visual Studio"));

    /// <summary>
    /// 看有没有 VS Code 窗口已经打开了这个项目目录（标题形如「文件 - 目录名 - Visual Studio Code」），
    /// 有就最大化前置，不再新开一个空窗口。
    /// </summary>
    /// <param name="folder">项目目录。</param>
    /// <returns>找到并激活了返回 true；没找到返回 false。</returns>
    private static bool TryActivateVsCode(string folder)
    {
        var name = new DirectoryInfo(folder).Name;
        if (string.IsNullOrWhiteSpace(name)) return false;

        return ActivateWindow(FindWindowByTitle("Code", name, "Visual Studio Code"));
    }

    /// <summary>
    /// 在指定进程里找主窗口标题同时含「项目名」和「产品名」的那个，返回它的窗口句柄。
    /// 标题里还可能带当前文件名，所以优先挑「名字 - 」开头或「 - 名字 - 」在中间的，
    /// 避免短目录名（如 <c>App</c>）命中 <c>MyApp</c>。
    /// 注意 VS Code 的 GPU / 渲染子进程也叫 Code.exe，但它们没有主窗口标题，会被过滤掉。
    /// </summary>
    /// <param name="processName">进程名，如 <c>devenv</c> / <c>Code</c>。</param>
    /// <param name="name">解决方案名或目录名。</param>
    /// <param name="product">标题里的产品名，如 <c>Visual Studio Code</c>。</param>
    /// <returns>窗口句柄；没找到返回 <see cref="IntPtr.Zero"/>。</returns>
    private static IntPtr FindWindowByTitle(string processName, string name, string product)
    {
        var window = Process.GetProcessesByName(processName)
            .Select(p => new { Process = p, Title = p.MainWindowTitle })
            .Where(x => !string.IsNullOrWhiteSpace(x.Title)
                        && x.Title.Contains(name, StringComparison.OrdinalIgnoreCase)
                        && x.Title.Contains(product, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Title.StartsWith(name + " - ", StringComparison.OrdinalIgnoreCase)
                                    || x.Title.Contains(" - " + name + " - ", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();

        if (window is null) return IntPtr.Zero;

        var handle = window.Process.MainWindowHandle;
        window.Process.Dispose();
        return handle;
    }

    /// <summary>
    /// 把窗口最大化并抢到前台。最小化的会恢复再最大化；本来就最大化的保持最大化。
    /// <c>SetForegroundWindow</c> 被系统挡回来时，把本线程临时挂到当前前台线程上再试一次。
    /// </summary>
    /// <param name="handle">目标窗口句柄。</param>
    /// <returns>成功激活返回 true；句柄无效或抢不到前台返回 false。</returns>
    private static bool ActivateWindow(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return false;

        // 别用 SW_RESTORE(9)——那会把最大化的窗口退回成普通大小，看着像被压小了。
        ShowWindow(handle, SwShowMaximized);
        if (SetForegroundWindow(handle)) return true;

        var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var currentThread = GetCurrentThreadId();

        if (foregroundThread == 0 || foregroundThread == currentThread) return false;

        AttachThreadInput(currentThread, foregroundThread, true);
        var ok = SetForegroundWindow(handle);
        AttachThreadInput(currentThread, foregroundThread, false);
        return ok;
    }

    /// <summary>
    /// <c>ShowWindow</c> 的显示参数：最大化并激活。最小化的窗口会先还原再最大化；
    /// 本来就最大化的窗口保持最大化。不要用 SW_RESTORE(9)——它会把最大化取消成普通大小。
    /// </summary>
    private const int SwShowMaximized = 3;

    /// <summary>把窗口放到前台。</summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>显示 / 还原 / 激活一个窗口。</summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <param name="nCmdShow">显示方式，这里只用 <see cref="SwShowMaximized"/>。</param>
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>取当前前台窗口句柄。</summary>
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>取某个窗口所属的线程 Id。</summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="processId">接收进程 Id（这里用不到）。</param>
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// <summary>把两条线程的输入队列临时绑在一起，绕开前台窗口的抢占限制。</summary>
    /// <param name="idAttach">要挂上去的线程。</param>
    /// <param name="idAttachTo">被挂的线程。</param>
    /// <param name="attach">true 绑定，false 解绑。</param>
    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    /// <summary>取当前线程 Id（kernel32）。</summary>
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>从项目目录往上逐层找最近的解决方案文件。</summary>
    /// <param name="folder">起始目录。</param>
    /// <returns>解决方案的完整路径；找不到返回 null。</returns>
    private static string? FindSolution(string folder)
    {
        var dir = new DirectoryInfo(folder);
        for (var depth = 0; dir is not null && depth < 6; depth++, dir = dir.Parent)
        {
            var solution = dir.EnumerateFiles("*.sln").Concat(dir.EnumerateFiles("*.slnx"))
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (solution is not null) return solution.FullName;
        }

        return null;
    }

    /// <summary>在项目目录里找第一个 .csproj（没有解决方案时的退路）。</summary>
    /// <param name="folder">项目目录。</param>
    /// <returns>项目文件的完整路径；找不到返回 null。</returns>
    private static string? FindProjectFile(string folder)
        => new DirectoryInfo(folder).EnumerateFiles("*.csproj")
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault()?.FullName;

    /// <summary>
    /// 找 devenv.exe：扫 <c>%ProgramFiles%\Microsoft Visual Studio\版本\版本号\Common7\IDE\devenv.exe</c>，
    /// 版本号目录名倒序（2022 排在 2019 前面）。没装 Visual Studio 返回 null。
    /// </summary>
    /// <returns>devenv.exe 的完整路径；找不到返回 null。</returns>
    private static string? FindDevEnv()
    {
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var vsDir = System.IO.Path.Combine(Environment.GetFolderPath(root), "Microsoft Visual Studio");
            if (!Directory.Exists(vsDir)) continue;

            var found = Directory.EnumerateDirectories(vsDir)
                .OrderByDescending(d => System.IO.Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
                .SelectMany(version => Directory.EnumerateDirectories(version))
                .Select(edition => System.IO.Path.Combine(edition, "Common7", "IDE", "devenv.exe"))
                .FirstOrDefault(File.Exists);

            if (found is not null) return found;
        }

        return null;
    }
}

using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace FastDiff;

/// <summary>
/// WebView2 에 내장 HTML(web/index.html)을 띄우는 껍데기.
/// 비교(diff)와 화면은 모두 페이지에서 처리하고, 호스트는 파일 읽기(인코딩 판별)·클립보드·창 제목만 맡는다.
/// 페이지는 디스크에 풀지 않고 WebResourceRequested 로 메모리에서 응답한다.
/// </summary>
public class MainForm : Form
{
    private const string VirtualHost = "fastdiff.local";
    private const string PageHeaders = "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store";
    private const string AppTitle = "FastDiff";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        // 한글을 \uXXXX 로 늘리지 않도록
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly byte[] _page = LoadPage();
    private readonly string[] _startupFiles;
    private bool _dirty;

    public MainForm(string[] args)
    {
        _startupFiles = args.Where(File.Exists).Take(2).ToArray();

        Text = AppTitle;
        Width = 1600;
        Height = 1000;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Controls.Add(_web);

        Load += async (_, _) => await InitAsync();
        FormClosing += (_, e) =>
        {
            if (_dirty && MessageBox.Show(this, "저장하지 않은 수정이 있습니다. 닫을까요?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                e.Cancel = true;
        };
    }

    private async Task InitAsync()
    {
        var appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppTitle);
        Directory.CreateDirectory(appDir);

        CoreWebView2Environment env;
        try
        {
            env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(appDir, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show(this, "Microsoft Edge WebView2 런타임이 필요합니다.\n다운로드 페이지를 열까요?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true });
            }
            Close();
            return;
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "초기화 실패: " + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        var core = _web.CoreWebView2;
        core.AddWebResourceRequestedFilter($"https://{VirtualHost}/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(_page), 200, "OK", PageHeaders);
        };

        var settings = core.Settings;
        settings.IsStatusBarEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false; // F5·Ctrl+F 등은 페이지가 직접 처리
        settings.IsZoomControlEnabled = false;             // Ctrl+휠 = 페이지의 글자 크기 조절
        settings.AreDefaultContextMenusEnabled = false;    // "새로 고침" 메뉴로 상태가 날아가는 것 방지

        core.WebMessageReceived += async (_, e) => await OnWebMessageAsync(e);
        core.Navigate($"https://{VirtualHost}/index.html");
    }

    private async Task OnWebMessageAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();
            var side = root.TryGetProperty("side", out var s) ? s.GetString() ?? "L" : "L";

            switch (type)
            {
                case "ready":
                    for (var i = 0; i < _startupFiles.Length; i++)
                        await SendFileAsync(i == 0 ? "L" : "R", _startupFiles[i]);
                    break;

                case "open":
                    using (var dlg = new OpenFileDialog { Title = side == "L" ? "왼쪽 파일 열기" : "오른쪽 파일 열기", Filter = "모든 파일 (*.*)|*.*", Multiselect = true })
                    {
                        if (dlg.ShowDialog(this) != DialogResult.OK) break;
                        // 두 개를 고르면 왼쪽/오른쪽에 하나씩
                        if (dlg.FileNames.Length >= 2)
                        {
                            await SendFileAsync("L", dlg.FileNames[0]);
                            await SendFileAsync("R", dlg.FileNames[1]);
                        }
                        else
                        {
                            await SendFileAsync(side, dlg.FileName);
                        }
                    }
                    break;

                case "reload":
                    var path = root.GetProperty("path").GetString();
                    if (!string.IsNullOrEmpty(path)) await SendFileAsync(side, path);
                    break;

                case "clipboard":
                    var text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
                    Post(new { type = "file", side, name = "클립보드", path = (string?)null, encoding = "", size = text.Length, text });
                    break;

                case "drop":
                    // postMessageWithAdditionalObjects 로 넘어온 파일 (경로 포함)
                    var files = e.AdditionalObjects?.OfType<CoreWebView2File>().Select(f => f.Path).Where(File.Exists).ToList() ?? new List<string>();
                    if (files.Count >= 2)
                    {
                        await SendFileAsync("L", files[0]);
                        await SendFileAsync("R", files[1]);
                    }
                    else if (files.Count == 1)
                    {
                        await SendFileAsync(side, files[0]);
                    }
                    break;

                case "save":
                    await SaveAsync(root, side);
                    break;

                case "dirty":
                    _dirty = root.TryGetProperty("value", out var dv) && dv.ValueKind == JsonValueKind.True;
                    break;

                case "title":
                    var t = root.GetProperty("text").GetString();
                    Text = string.IsNullOrEmpty(t) ? AppTitle : $"{t} - {AppTitle}";
                    break;
            }
        }
        catch (Exception ex)
        {
            Post(new { type = "error", message = ex.Message });
        }
    }

    /// <summary>편집 내용 저장. 경로가 없으면(클립보드·새 텍스트) 저장 대화상자. 원래 인코딩을 유지한다.</summary>
    private async Task SaveAsync(JsonElement root, string side)
    {
        var path = root.TryGetProperty("path", out var p) ? p.GetString() : null;
        var name = root.TryGetProperty("name", out var n) ? n.GetString() : null;
        var encName = root.TryGetProperty("encoding", out var en) ? en.GetString() ?? "" : "";
        var text = root.GetProperty("text").GetString() ?? "";

        if (string.IsNullOrEmpty(path))
        {
            using var dlg = new SaveFileDialog
            {
                Title = side == "L" ? "왼쪽 내용 저장" : "오른쪽 내용 저장",
                Filter = "모든 파일 (*.*)|*.*",
                FileName = SafeFileName(name),
                OverwritePrompt = true,
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            path = dlg.FileName;
            if (string.IsNullOrEmpty(encName)) encName = "UTF-8";
        }

        var bytes = Encode(text, encName);
        if (bytes is null)
        {
            if (MessageBox.Show(this, $"{encName} 로 표현할 수 없는 문자가 있습니다.\nUTF-8 로 저장할까요?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            encName = "UTF-8";
            bytes = Encode(text, encName)!;
        }

        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            Post(new { type = "saved", side, path, name = Path.GetFileName(path), encoding = encName, size = bytes.Length });
        }
        catch (Exception ex)
        {
            Post(new { type = "error", message = $"{path}\n저장 실패: {ex.Message}" });
        }
    }

    private static string SafeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "새 텍스트.txt";
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return Path.HasExtension(name) ? name : name + ".txt";
    }

    private static byte[]? Encode(string text, string encName)
    {
        static byte[] WithPreamble(Encoding e, string t) => e.GetPreamble().Concat(e.GetBytes(t)).ToArray();
        switch (encName)
        {
            case "UTF-8 BOM": return WithPreamble(new UTF8Encoding(true), text);
            case "UTF-16 LE": return WithPreamble(new UnicodeEncoding(false, true), text);
            case "UTF-16 BE": return WithPreamble(new UnicodeEncoding(true, true), text);
            case "CP949":
                try
                {
                    return Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback).GetBytes(text);
                }
                catch (EncoderFallbackException)
                {
                    return null;
                }
            default: return new UTF8Encoding(false).GetBytes(text);
        }
    }

    private async Task SendFileAsync(string side, string path)
    {
        try
        {
            var (text, encoding, size) = await Task.Run(() => ReadText(path));
            Post(new { type = "file", side, name = Path.GetFileName(path), path, encoding, size, text });
        }
        catch (Exception ex)
        {
            Post(new { type = "error", message = $"{path}\n읽기 실패: {ex.Message}" });
        }
    }

    /// <summary>BOM → UTF-8(엄격) → CP949 순으로 판별. 다른 프로세스가 쓰는 중인 로그 파일도 읽을 수 있게 공유 모드로 연다.</summary>
    private static (string Text, string Encoding, long Size) ReadText(string path)
    {
        byte[] bytes;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var ms = new MemoryStream())
        {
            fs.CopyTo(ms);
            bytes = ms.ToArray();
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "UTF-8 BOM", bytes.Length);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 LE", bytes.Length);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 BE", bytes.Length);

        try
        {
            return (new UTF8Encoding(false, true).GetString(bytes), "UTF-8", bytes.Length);
        }
        catch (DecoderFallbackException)
        {
            return (Encoding.GetEncoding(949).GetString(bytes), "CP949", bytes.Length);
        }
    }

    private void Post(object message) => _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, JsonOptions));

    private static byte[] LoadPage()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("FastDiff.index.html")
                           ?? throw new InvalidOperationException("내장 페이지를 찾을 수 없습니다.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}

using System.Text;

namespace FastDiff;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // CP949(EUC-KR) 파일 읽기용
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args));
    }
}

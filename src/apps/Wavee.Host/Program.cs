using Wavee;

static class Program
{
    [STAThread]
    static int Main(string[] args) => App.RunService(args, uiInstalled: false);
}

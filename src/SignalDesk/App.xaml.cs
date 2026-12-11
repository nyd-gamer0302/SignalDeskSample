using SignalDesk.Infrastructure;
using SignalDesk.Theming;
using SignalDesk.Views;
using System;
using System.Windows;

namespace SignalDesk
{
    public partial class App : Application
    {
        /// <summary>앱 전체에서 하나. 실제 시스템이라면 Redis 연결이 이 자리에 온다.</summary>
        public static IKeyValueStore Store { get; } = new InMemoryStore();

        private MockSignalServer _server;

        static App()
        {
            // DevExpress 테마는 창이 하나라도 만들어지기 전에 정해야 한다
            ThemeManager.Initialize(Environment.GetCommandLineArgs());
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            ThemeManager.ApplyPalette(this);   // 어떤 창보다도 먼저 색 사전을 끼운다
            base.OnStartup(e);

            _server = new MockSignalServer(Store);
            _server.Start();

            var main = new MainWindow();
            MainWindow = main;
            main.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _server?.Dispose();
            base.OnExit(e);
        }
    }
}

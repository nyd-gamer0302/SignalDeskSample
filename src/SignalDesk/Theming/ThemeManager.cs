using DevExpress.Xpf.Core;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace SignalDesk.Theming
{
    public enum AppThemeKind { Light, Dark }

    /// <summary>
    /// 테마는 시작할 때 한 번 정한다.
    ///   · 색은 이름 붙은 토큰 사전(Themes/Light.xaml · Dark.xaml) 두 벌 중 하나를 App 리소스 맨 앞에 끼운다
    ///   · DevExpress 표의 테마도 같은 시점에 맞춘다
    /// 화면은 색을 직접 쓰지 않고 토큰 이름만 쓰므로, 새 화면도 두 테마에서 함께 맞는다.
    /// 바꾸면 다음 실행부터 적용된다(실행 중 전환은 하지 않는다 — 모든 창을 다시 그려야 하는 비용에 비해 얻는 것이 적다).
    /// </summary>
    public static class ThemeManager
    {
        public static AppThemeKind Current { get; private set; } = AppThemeKind.Dark;

        private static string SettingsPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SignalDeskSample", "settings.json");

        private sealed class Settings { public AppThemeKind Theme { get; set; } }

        /// <summary>App 정적 생성자에서 부른다(DevExpress 테마는 창이 만들어지기 전에 정해야 한다).</summary>
        public static void Initialize(string[] args)
        {
            Current = Load();
            foreach (var a in args ?? Array.Empty<string>())
            {
                if (a.Equals("--theme=dark", StringComparison.OrdinalIgnoreCase)) Current = AppThemeKind.Dark;
                if (a.Equals("--theme=light", StringComparison.OrdinalIgnoreCase)) Current = AppThemeKind.Light;
            }
            CompatibilitySettings.UseLightweightThemes = true;
            ApplicationThemeHelper.ApplicationThemeName = Current == AppThemeKind.Dark ? Theme.Win11DarkName : Theme.Win11LightName;
        }

        /// <summary>App.OnStartup 첫머리, 어떤 창보다도 먼저 부른다.</summary>
        public static void ApplyPalette(Application app)
        {
            var light = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Light.xaml") };
            var dark = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Dark.xaml") };
            CheckSameKeys(light, dark);
            app.Resources.MergedDictionaries.Insert(0, Current == AppThemeKind.Dark ? dark : light);
        }

        public static void Save(AppThemeKind kind)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings { Theme = kind }));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"테마 설정 저장 실패: {ex.Message}");
            }
        }

        private static AppThemeKind Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                    return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath))?.Theme ?? AppThemeKind.Dark;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"테마 설정 읽기 실패: {ex.Message}");
            }
            return AppThemeKind.Dark;   // 기본은 원래 프로젝트처럼 다크
        }

        /// <summary>두 사전의 키가 하나라도 다르면 디버그 빌드에서 바로 알린다(한쪽에만 색을 넣는 실수 방지).</summary>
        [Conditional("DEBUG")]
        private static void CheckSameKeys(ResourceDictionary a, ResourceDictionary b)
        {
            var ka = a.Keys.Cast<object>().Select(k => k.ToString()).ToHashSet();
            var kb = b.Keys.Cast<object>().Select(k => k.ToString()).ToHashSet();
            if (!ka.SetEquals(kb))
            {
                var diff = string.Join(", ", ka.Except(kb).Concat(kb.Except(ka)));
                Debug.Fail($"Light.xaml 과 Dark.xaml 의 키가 다릅니다: {diff}");
            }
        }

        /// <summary>코드에서 색 토큰을 읽는다(지도 타일처럼 XAML 밖에서 그리는 곳).</summary>
        public static Color Color(string key) =>
            Application.Current.TryFindResource(key) is Color c ? c : Colors.Magenta;
    }
}

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace SignalDesk.Windowing
{
    /// <summary>
    /// 창 열기를 한곳에서 한다.
    ///   · 같은 종류의 창은 하나만 — 이미 열려 있으면 앞으로 가져온다
    ///   · 새 창은 화면 밖에서 먼저 그린 뒤 꺼낸다(흰 바탕이 번쩍이는 것을 막는다)
    /// </summary>
    public static class WindowManager
    {
        private static readonly Dictionary<Type, Window> Open = new();

        public static T OpenOrActivate<T>(Window owner, Func<T> create) where T : Window
        {
            if (Open.TryGetValue(typeof(T), out var existing) && existing.IsLoaded)
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return (T)existing;
            }

            var win = create();
            win.Owner = owner;
            win.Closed += (s, e) => Open.Remove(typeof(T));
            Open[typeof(T)] = win;
            ShowWithoutFlash(win, () => CenterOn(win, owner));
            return win;
        }

        /// <summary>
        /// WPF 창은 표시된 뒤 첫 프레임이 그려지기 전까지 잠깐 흰 바탕이 보인다(다크 화면에서 특히 눈에 띈다).
        /// 그래서 화면 밖(-32000)에 먼저 띄워 두 프레임을 그린 뒤 제자리로 옮긴다.
        /// 프레임은 CompositionTarget.Rendering 이벤트로 센다.
        /// </summary>
        public static void ShowWithoutFlash(Window win, Action placeOnScreen)
        {
            win.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Left = -32000;
            win.Top = -32000;
            win.Show();

            int frames = 0;
            EventHandler onRender = null;
            onRender = (s, e) =>
            {
                if (++frames < 2) return;   // 1프레임: 화면 밖에서 그리기만
                CompositionTarget.Rendering -= onRender;
                placeOnScreen();            // 2프레임: 내용이 다 그려진 뒤 꺼낸다
            };
            CompositionTarget.Rendering += onRender;
        }

        /// <summary>owner 가 있는 모니터의 작업 영역 가운데. 작업 영역보다 크면 줄이기만 한다.</summary>
        private static void CenterOn(Window win, Window owner)
        {
            Rect area = SystemParameters.WorkArea;
            if (owner != null && owner.WindowState != WindowState.Minimized)
                area = new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);

            double w = Math.Min(win.Width, SystemParameters.WorkArea.Width - 40);
            double h = Math.Min(win.Height, SystemParameters.WorkArea.Height - 40);
            win.Width = w;
            win.Height = h;
            win.Left = area.Left + (area.Width - w) / 2;
            win.Top = Math.Max(SystemParameters.WorkArea.Top, area.Top + (area.Height - h) / 2);
        }
    }
}

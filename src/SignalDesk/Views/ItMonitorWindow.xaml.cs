using SignalDesk.Domain;
using SignalDesk.Infrastructure;
using SignalDesk.Windowing;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace SignalDesk.Views
{
    /// <summary>
    /// 교차로 운영 감시. 고른 교차로의 1초 상태와 제어 명령(Redis 요청/응답)을 보여 준다.
    /// 값은 메인 창이 1초마다 고치는 같은 Intersection 객체를 바인딩하므로 따로 읽지 않는다.
    /// </summary>
    public partial class ItMonitorWindow : WindowBase
    {
        private readonly CommandClient _commands;
        private Intersection _it;

        public ItMonitorWindow(CommandClient commands)
        {
            InitializeComponent();
            _commands = commands;
            BarTrack.SizeChanged += (s, e) => UpdateTexts();
            Closed += (s, e) => { if (_it != null) _it.PropertyChanged -= OnItChanged; };
        }

        public void ShowIntersection(Intersection it)
        {
            if (ReferenceEquals(_it, it)) return;
            if (_it != null) _it.PropertyChanged -= OnItChanged;
            _it = it;
            _it.PropertyChanged += OnItChanged;
            DataContext = it;
            ReqLog.Children.Clear();
            AddLog("명령을 누르면 요청 → 대기 → 응답이 여기에 보입니다.", "Text.Secondary");
            UpdateTexts();
        }

        private void OnItChanged(object sender, PropertyChangedEventArgs e) => UpdateTexts();

        private void UpdateTexts()
        {
            if (_it == null) return;
            ModeText.Text = _it.Status switch
            {
                IntersectionStatus.Central => "중앙제어",
                IntersectionStatus.Local => "로컬제어",
                IntersectionStatus.Flash => "점멸",
                IntersectionStatus.Off => "소등",
                IntersectionStatus.Transit => "전이",
                IntersectionStatus.Reserved => "예약명령",
                _ => "알 수 없음",
            };
            bool lost = _it.Status == IntersectionStatus.CommLost;
            CommText.Text = lost ? "끊김" : "정상";
            CommText.SetResourceReference(TextBlock.ForegroundProperty, lost ? "State.FaultText" : "State.Ok");
            if (BarTrack.ActualWidth > 0) BarFill.Width = BarTrack.ActualWidth * Math.Clamp(_it.Progress, 0, 1);
        }

        private async void OnCommand(object sender, RoutedEventArgs e)
        {
            if (_it == null) return;
            var btn = (Button)sender;
            string cmd = (string)btn.Content;
            var it = _it;

            // 창 안 대화상자 — 사용자가 누를 때까지 이 줄에서 기다린다
            if (cmd is "점멸" or "소등" && !Confirm($"{it.Title} 에 「{cmd}」 명령을 보냅니다.\n교차로 신호가 바로 바뀝니다.", $"{cmd} 명령", "보내기"))
                return;

            ReqLog.Children.Clear();
            btn.IsEnabled = false;
            TextBlock waitLine = null;
            var progress = new Progress<string>(line =>
            {
                // 「대기」 줄은 새로 쌓지 않고 한 줄을 고쳐 쓴다
                if (line.StartsWith("…") && waitLine != null) { waitLine.Text = line; return; }
                var t = AddLog(line, line.StartsWith("…") ? "State.WarnText" : "Text.Primary");
                if (line.StartsWith("…")) waitLine = t;
            });

            CommandResult r;
            using (CommandClient.BeginSession())
                r = await _commands.SendAsync(it.No, cmd, progress);

            btn.IsEnabled = true;
            if (r.Ok) AddLog($"✓ 응답 수신 · {r.Message} · {r.Elapsed.TotalSeconds:0.0}초", "State.Ok");
            else
            {
                AddLog($"✕ {(r.TimedOut ? "시간 초과" : "실패")} · {r.Message}", "State.FaultText");
                ShowWarning($"{it.Title}: {r.Message}", $"{cmd} 명령 실패");
            }
        }

        private TextBlock AddLog(string text, string brushKey)
        {
            var t = new TextBlock { Text = text, FontSize = 13, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            ReqLog.Children.Add(t);
            return t;
        }
    }
}

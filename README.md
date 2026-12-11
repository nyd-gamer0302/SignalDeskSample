# SignalDesk Sample

가상 도시의 교통신호를 감시·제어하는 **WPF 데스크톱 예제 앱**입니다.
실무에서 만든 교통신호제어 관제 클라이언트의 핵심 기법을 **회사 코드 없이 처음부터 다시 짠** 포트폴리오용 예제입니다.
지명·교차로·서버는 모두 가상이고, 서버 없이도 혼자 돌아갑니다(프로세스 안의 모의 Redis + 모의 신호 서버).

## 실행

```powershell
dotnet build src/SignalDesk/SignalDesk.csproj
src/SignalDesk/bin/Debug/net8.0-windows/SignalDesk.exe            # 다크 테마(기본)
src/SignalDesk/bin/Debug/net8.0-windows/SignalDesk.exe --theme=light
```

- .NET 8 SDK, Windows
- **DevExpress WPF 25.2** 를 씁니다(표 · 테마). 빌드하려면 DevExpress 라이선스와 NuGet 소스가 있어야 합니다.

## 화면

| 메뉴 | 내용 |
|---|---|
| 교차로 → 메인 지도 | 교차로 48곳이 1초마다 상태색으로 바뀌는 지도, 진입 도로 위 이동류 화살표, 왼쪽 목록 · 상태 범례, 오른쪽 위 상태 필터 |
| 교차로 → 교차로 운영 감시 | 고른 교차로의 현시 · 주기 진행, 제어 명령(점멸 · 소등 · 수동 진행 · 중앙제어 복귀)의 요청 → 대기 → 응답 |
| 교차로 → 신호 계획 편집 | DevExpress 표: A링 · B링 밴드 헤더, 고친 칸 · 주기 불일치 조건부 서식, 되돌리기, 엑셀 내보내기 |
| 로그 → 상태 알림 이력 | 확정된 상태 변화 알림 전부 |
| 환경설정 → 화면 테마 | 다크 / 화이트 |

## 코드에서 볼 곳

| 기법 | 파일 | 요점 |
|---|---|---|
| 지도 컨트롤 직접 구현 | `Map/TileMapControl.cs`, `Map/ProceduralTileSource.cs` | 보이는 타일만 계산 → 동시 12개까지 받기(`SemaphoreSlim`) → 메모리 캐시 256장(LRU) → 배치. 다시 그리기 요청은 플래그 두 개로 합치고, 타일 `Image` 는 키별로 재사용한다 |
| 연속 줌 · 빈 곳 없는 타일 | `Map/TileMapControl.cs` | 휠 한 칸 = 1레벨, 화면은 매 프레임 남은 거리의 18%씩(`CompositionTarget.Rendering`), 커서 아래 지점 고정. 새 레벨 타일이 오기 전에는 캐시의 윗 레벨(최대 3단계) · 아랫 레벨 타일을 늘리거나 줄여 깔아 둔다 |
| 이동류 화살표 1초 갱신 | `Map/MovementLayer.cs`, `Map/RoadNetwork.cs` | 화면에 보이는 교차로만 읽고, 앞 주기가 안 끝났으면 건너뛰고, 조회는 게이트 하나로 줄 세우고, 결과는 0.1초 모아 한 번에 그린다. 화살표는 진입 도로 위 · 도로 방향으로, 크기와 거리는 줌의 연속 함수(줌 중에도 지도와 함께 움직인다) |
| 1초 갱신과 UI 스레드 | `Infrastructure/PollingService.cs`, `Views/MainWindow.xaml.cs` | 백그라운드 폴러가 MGET 한 번으로 읽고, 화면 반영만 `Dispatcher.BeginInvoke` 로 넘긴다. 주기는 서비스가 아니라 만드는 쪽이 정한다 |
| 알림 확정 · 묶음 | `Alerts/StatusAlertDetector.cs`, `Alerts/AlertNotifier.cs` | 같은 값이 3번(전이 10번) 이어져야 확정, 켤 때 이미 그 상태면 무시, 같은 순간 여러 곳은 한 장으로 |
| Redis 요청/응답 | `Infrastructure/CommandClient.cs`, `Infrastructure/MockSignalServer.cs` | 세션 ID 와 함께 큐에 넣고 응답 키를 50ms 간격으로 확인, 시간 초과. `AsyncLocal` 로 한 작업의 여러 명령을 같은 세션으로 묶는다 |
| 창 안 대화상자 | `Windowing/WindowBase.cs` | OS 메시지 상자 대신 창 위 카드. `Dispatcher.PushFrame` 으로 동기 대기해 `MessageBox.Show` 자리에 그대로 바꿔 끼울 수 있다 |
| 흰 번쩍임 없는 창 열기 | `Windowing/WindowManager.cs` | 화면 밖(-32000)에서 띄워 두 프레임 그린 뒤 제자리로 옮긴다. 같은 종류 창은 하나만 |
| 색 토큰 테마 | `Themes/Dark.xaml`, `Themes/Light.xaml`, `Theming/ThemeManager.cs` | 두 사전의 키가 같아야 한다(디버그 빌드에서 대조). 시작할 때 한 벌을 끼우고 DevExpress 테마도 함께 맞춘다 |

## 구조

```
Views/           메인 · 감시 · 계획 편집 · 알림 이력 (코드 비하인드)
Windowing/       WindowBase(창 안 대화상자) · WindowManager(창 열기)
Map/             타일 지도 컨트롤 · 타일 생성 · 도로망 · 이동류 화살표 층
Infrastructure/  IKeyValueStore(모의 Redis) · 폴러 · 명령 클라이언트 · 모의 서버
Alerts/          상태 알림 확정 · 묶음
Domain/          교차로 · 상태 색 · 계획 행 · 이동류
Themes/ Theming/ 색 토큰 · 공용 스타일 · 테마 적용
```

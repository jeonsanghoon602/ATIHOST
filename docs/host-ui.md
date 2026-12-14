# Host Simulator WPF 화면 사용법 (HOST-010)

WPF/MVVM 사용자 화면으로 통신 상태, 메시지 송수신, 수동 전송, Scenario 실행, 로그를
한 창에서 조작하고 확인한다. UI는 통신 SDK를 직접 호출하지 않으며, 모든 통신은
Application 계층(`IHsmsConnectionManager`, `IGemService`, `ScenarioRunner`)을 통해 수행한다.

## 구조

```text
App.xaml.cs
→ Composition/AppServices   (합성 루트: 유일하게 Protocol을 참조해 Secs4NetAdapter 생성)
→ ViewModels                (Application/Domain 추상화에만 의존, SDK 미참조)
→ Views (MainWindow.xaml)
```

- 상태/수신 이벤트는 통신 스레드에서 발생하므로 `Dispatcher`로 UI 스레드에 전달한다.
- 모든 명령은 비동기(`AsyncRelayCommand`)로 실행되어 UI를 차단하지 않는다.
- 파일 로그 기록은 `BackgroundLogWriter`(전용 백그라운드 스레드)로 오프로드하여 통신 수신 루프가
  디스크 쓰기를 기다리지 않는다.
- 앱 종료 시 `BackgroundLogWriter`는 제한 시간(기본 2초)까지 큐를 비운다. 디스크 지연 등으로
  제한 시간 내에 비우지 못하면 종료는 계속하되, 미저장 로그 건수를 메시지 상자로 사용자에게 표시한다
  (유실을 조용히 넘기지 않는다).

## 상단 상태 바 (항상 표시)

- Profile 선택, HSMS 상태, GEM 상태를 실시간으로 표시한다(연결 시 초록, Online 시 파랑).
- 버튼: Connect / Disconnect / Linktest / Establish Comm / Online / Offline.
  각 버튼은 현재 상태에서 허용될 때만 활성화되며, Scenario 실행 중에는 수동 상태 변경 버튼이
  비활성화된다(중단은 Scenario 탭의 Cancel 사용).

## 탭

### 모니터 / 수동 전송
- 왼쪽: 송수신 메시지 목록(시간, 방향, 헤더). 행 선택 시 Parsed/Raw 상세를 아래에 표시한다.
  - 대량 로그 대응: 수신은 큐에 모았다가 타이머로 일괄 반영하고, 가상화 리스트와
    최대 행 수(`MonitorMaxRows`) 제한으로 화면이 멈추지 않는다. 일시정지/지우기/자동 스크롤 지원.
- 오른쪽: 수동 메시지 전송. 템플릿(S1F1, S2F41 골격)을 고르거나 JSON으로 직접 편집한 뒤 전송한다.
  전송은 GEM 상태 정책을 따른다. GEM 전이가 걸린 S1F13/S1F15/S1F17은 상태 불일치를 막기 위해
  수동 전송에서 차단하며, 상단의 Establish Comm / Online / Offline 전용 버튼을 사용한다.

### Scenario
- Scenario 폴더(`ScenariosDirectory`)의 `*.json` 목록에서 선택하면 단계 정의를 보여준다.
- 실행(Run)/취소(Cancel)가 가능하며, 완료 후 단계별 결과(상태·소요시간·상세)를 표로 보여주고
  결과 JSON을 `ScenarioResultsDirectory`에 자동 저장한다.
- 실행은 연결이 해제된 상태에서만 시작할 수 있다(대표 Scenario가 `connect`로 시작하기 때문).

### Equipment Profile
- JSON Profile 목록을 읽어 선택·편집·추가·저장·삭제한다.
- 저장 시 `EquipmentProfile` 검증(IP/Port/Device ID/T3~T8/Reconnect)을 거치고 오류를 표시한다.

### 이벤트 로그
- 애플리케이션 로그(상태 변경 사유, 오류 등)를 실시간 표시한다.
- 검색어로 필터링하고, 현재 표시 내용을 파일로 저장할 수 있다.

## 설정 (App.config)

| 키 | 기본값 | 설명 |
| --- | --- | --- |
| `LogDirectory` | `logs` | 텍스트/메시지 로그 폴더 |
| `ProfilesPath` | `profiles.json` | Equipment Profile 파일 |
| `ScenariosDirectory` | `scenarios` | Scenario 파일 폴더 |
| `ScenarioResultsDirectory` | `logs\scenario-results` | Scenario 결과 저장 폴더 |
| `MonitorMaxRows` | `2000` | 모니터에 유지하는 최대 행 수 |
| `EventLogMaxRows` | `5000` | 이벤트 로그에 유지하는 최대 행 수 |

## 실행

```bash
dotnet build HostSimulator.sln -c Debug -p:Platform=x64
```

빌드 후 `HostSimulator.App\bin\x64\Debug\net472\HostSimulator.App.exe`를 실행한다.
실제 설비 전에 Equipment Simulator를 대상으로 검증한다.

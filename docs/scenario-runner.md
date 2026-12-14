# 자동 Scenario Runner (HOST-009)

JSON Scenario를 순서대로 실행하고 단계별 Pass/Fail, 시작·종료·소요 시간을 결과 파일로 저장한다.

## 실행

로컬 Equipment Simulator(loopback)만 허용한다. 실제 설비에는 사용하지 않는다.

```powershell
.\HostSimulator.Poc\bin\x64\Debug\net472\HostSimulator.Poc.exe scenario .\HostSimulator.Poc\Scenarios\s2f41-s6f11.scenario.json 127.0.0.1 6000 active 1
```

- 결과 파일: `logs\scenario-results\<Scenario 이름>-<시작 시각>.json` (마지막 인자로 폴더 지정 가능)
- 취소: 실행 중 `Ctrl+C`
- 종료 코드: `0` PASS, `1` 인자 오류, `2` FAIL 또는 실행 오류, `3` 취소

예제의 `REPLACE_WITH_RCMD`는 자리표시자다. 설비 사양의 RCMD가 확정되지 않았으므로(#21, OI-009) Simulator가 지원하는 값으로 바꿔서 실행한다. CEID `1320`도 Simulator가 보내는 값에 맞춘다.

## 형식

```json
{ "name": "이름", "defaultTimeoutSeconds": 45, "steps": [ { "action": "connect" } ] }
```

모든 단계는 `action`, 선택 항목 `name`, `timeoutSeconds`(0 초과 3600 이하)를 가진다. 정의되지 않은 속성과 해당 `action`이 쓰지 않는 속성은 로딩 단계에서 거부한다.

| action | 추가 속성 | 동작 |
|--------|-----------|------|
| `connect` | — | HSMS 연결 후 Selected 확인 |
| `disconnect` | — | 연결 종료 |
| `establishCommunication` | — | S1F13/S1F14, COMMACK=0 확인 |
| `requestOnline` | — | S1F17/S1F18, ONLACK=0 또는 2 확인 |
| `send` | `message` | Primary 전송. W-Bit가 있으면 Secondary 수신까지 |
| `wait` | `stream`, `function`, `where` | 조건에 맞는 수신 메시지 대기 |
| `reply` | `message`, `to` | `wait`로 받은 Primary에 응답. `to` 생략 시 마지막 Primary |
| `assert` | `source`, `path`, `equals` | 필드 값 검사. `source` 생략 시 마지막 수신 메시지 |
| `delay` | `seconds` | 지정 시간 대기. `seconds`는 `timeoutSeconds`보다 짧아야 함 |

`establishCommunication`과 `requestOnline`은 이슈의 초기 명령 7개에 추가한 명령이다. `send`로 S1F13/S1F17을 보내면 GEM 상태가 갱신되지 않아 S2F41 같은 명령이 차단되기 때문이다.

### 메시지와 필드

- `message`: `{ "stream": 2, "function": 41, "wBit": true, "item": { ... } }`
- List Item: `{ "format": "List", "items": [ ... ] }`
- 그 외 Item: `{ "format": "U4", "value": 1320 }` 또는 배열. `format`은 `Ascii`, `Jis8`, `Binary`, `Boolean`, `U1`~`U8`, `I1`~`I8`, `F4`, `F8`
- `path`: 최상위 Item부터의 자식 Index(0부터). 예: S2F42 HCACK은 `[0]`, S6F11 CEID는 `[1]`
- `equals`는 형식과 값이 모두 같아야 일치한다.
- `where`: `[ { "path": [1], "equals": { ... } } ]`, 모든 조건을 만족해야 한다.

## 판정 규칙

- 단계 상태: `Passed`, `Failed`, `Timeout`, `Cancelled`, `Skipped`
- 첫 번째 실패에서 중단하고 남은 단계는 `Skipped`로 기록한다.
- 단계 Timeout과 T3 Timeout은 `Timeout`으로 기록하고 전체 결과는 `Failed`다.
- 수신 메시지는 도착 순서대로 보관하므로 `wait`보다 먼저 온 메시지도 놓치지 않는다.
- Scenario가 연 연결은 결과와 관계없이 종료한다. 연결 해제 오류를 포함해 종료가 실패하거나 10초를 넘기면 PASS였던 결과는 `Failed`가 되고, 원인은 결과 파일의 `cleanupError`에 남는다.
- 호출자가 미리 연 연결은 `disconnect` 단계로도 끊지 않으며 그 단계는 `Failed`가 된다.

## 제약

- Runner는 `reply` 단계로만 응답한다. 카탈로그 자동 응답(`CatalogMessageDispatcher`)을 같은 연결에 붙이면 안 된다. 따라서 `reply`하지 않은 S6F11/S5F1은 응답 없이 남는다.
- 설비의 S1F1/S1F13은 기존대로 `GemService`가 응답한다.
- `reply`는 수신 후 T3 이내에 실행해야 한다.

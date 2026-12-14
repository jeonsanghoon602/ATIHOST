# 비정상 시험 매트릭스 (HOST-011)

이 문서는 HOST-011의 비정상 시험 항목별로 (1) 자동 회귀 테스트가 어디까지 보장하는지, (2) Equipment Simulator 또는 실제 설비에서 사람이 추가로 수행해야 하는 수동 시험이 무엇인지 정리한다.

자동 테스트는 모두 `HostSimulator.Tests` xUnit 프로젝트에 있으며, 아래 명령으로 실행한다.

```powershell
dotnet test HostSimulator.Tests\HostSimulator.Tests.csproj -c Release -p:Platform=x64
```

범례: ✅ 자동 테스트로 커버 · 🟡 일부 자동 + 수동 보완 필요 · 🧪 시뮬레이터/설비 수동 시험 필요

| # | 비정상 항목 | 상태 | 대표 자동 테스트 | 수동 시험 메모 |
| --- | --- | --- | --- | --- |
| 1 | Secondary 미응답 / T3 Timeout | ✅ | `SecsMessageServiceTests.SendAsync_t3_timeout`, `SendAsync_T3Timeout_ViaSecsException`, `SendAsync_T3Timeout_StillLogsSentEntry`, `ConnectionTestServiceTests.TimeoutFailure_ReportsAsError` | 시뮬레이터에서 응답을 고의로 누락시켜 UI가 Timeout으로 판정하고 로그에 남는지 확인 |
| 2 | 잘못된 System Byte | 🟡 | `SecsMessageServiceTests.SendAsync_MissedWireId_ReturnsError`, `HandlePrimaryMessageCore_UsesRealSystemByte`, `GemRecoveryTests.EquipmentS1Primary_IsAnsweredWithSameSystemByte` | 자동 테스트는 SDK 추적 ID 조회 실패와 정상 System Byte 보존까지만 확인한다. **잘못된 ID의 Secondary가 진행 중인 요청을 오완료시키지 않는지는 미검증** → 시뮬레이터에서 System Byte가 틀린 응답을 주입해 요청이 T3까지 대기하고 오매칭되지 않는지 확인 |
| 3 | 예상하지 않은 Stream/Function (S9Fx, SxF0) | ✅ | `HandlePrimaryMessageCore_S9Message_FiresUnexpected`, `HandlePrimaryMessageCore_SxF0Message_FiresUnexpected`, `SendAsync_S9Error_ViaSecsException`, `SendAsync_SxF0Abort_ViaSecsException` | 시뮬레이터에서 정의되지 않은 S/F를 보내 "예상하지 않은 메시지"로 기록되는지 확인 |
| 4 | 잘못된 Data Type | ✅ | `SecsItemDataTests`, `SecsMessageDataTests`, `SecsMessageJsonReaderTests` (유효성/변환 테스트) | 수동 전송 화면에서 잘못된 형식을 입력해 안전하게 거부되는지 확인 |
| 5 | 중복 메시지 | ✅ | `HandlePrimaryMessageCore_ReplaceSameSystemByte_DisposesOldContext`, `ReplyAsync_DoubleReply_ThrowsInvalidOperation` | — |
| 6 | 지연 응답 | 🟡 | `SecsMessageServiceTests.CleanupExpiredPrimaries_DisposesExpiredContext`, T3 관련 테스트 | T3 초과 직후 도착하는 지연 응답을 시뮬레이터로 재현해 유실/오매칭이 없는지 확인 |
| 7 | TCP 강제 단절 | ✅ | `HsmsConnectionManagerTests.Connection_failure_does_not_crash`, `AutoReconnect_schedules_on_connection_loss` | 시뮬레이터/네트워크를 물리적으로 끊어 UI 상태 전이와 재접속 동작 확인 |
| 8 | 반복 재접속 | ✅ | `ConnectionTestServiceTests.HundredCycles_AllPass`, `Duplicate_disconnect_events_do_not_schedule_multiple_reconnects`, `GemRecoveryTests.SameProcess_Reconnect_RestoresOnline_AndAnswersEventsAndAlarms` | 장시간 반복 재접속(수백~수천 회)은 시뮬레이터 수동 시험으로 보완 |
| 9 | Scenario 실행 중 종료 | 🟡 | `ScenarioRunnerTests.Cancellation_DuringAStep_EndsAsCancelled`, `CancelledBeforeStart_RunsNothing`, `StartAsync_cancellation_propagates`, `CleanupWaitsForTheDisconnectTheStepStarted` | 자동 테스트는 Runner의 명시적 취소 경로만 확인한다. **WPF 종료 경로는 미실행이며 `MainViewModel.ShutdownAsync`는 실행 중 Scenario의 취소/완료를 기다리지 않는다** → 시뮬레이터에서 Scenario 실행 중 창을 닫아 자원 정리와 통신 종료가 안전한지 확인(취소는 Scenario 탭의 Cancel 사용) |
| 10 | 로그 저장 공간 부족 | 🟡 | `RollingFileLogWriterTests`(크기/보관 제한), `BackgroundLogWriterTests`(큐 포화 시 드롭·종료 미저장 보고) | 실제 디스크를 가득 채운 상태에서 쓰기 실패가 앱을 중단시키지 않는지 수동 확인 |
| 11 | 재접속 후 상태 복구 | ✅ | `GemRecoveryTests.SameProcess_Reconnect_RestoresOnline_AndAnswersEventsAndAlarms`, `Recovery_RunsOncePerSession_AndStopsWhenEstablishFails`, `LateRecoveryFromEarlierSession_SendsNothingOnTheNextSession` | — |
| 12 | 장시간 통신 | 🧪 | (프록시) `ConnectionTestServiceTests.HundredCycles_AllPass` | 시뮬레이터로 수 시간~수일 연속 통신하며 메모리/핸들 누수, 로그 증가, 상태 안정성 확인. 결과는 아래 "시험 기록"에 저장 |

## 장시간 통신 시험 기준(권장)

- 지속 시간: 최소 8시간 연속(가능하면 24시간 이상)
- 주기적 Linktest 및 이벤트 송수신 유지
- 판정: 비정상 종료 없음, 메모리/핸들 증가가 수렴, 재접속 후 Online 복구, 로그가 보관 정책 한도 내로 유지
- 중간에 강제 단절·재접속을 수 회 포함

## 시험 기록 저장 위치

- 자동 테스트 결과: CI 또는 `dotnet test` 출력(요약은 PR에 기록)
- Scenario 실행 결과: `logs\scenario-results\`
- 수동/장시간 시험 기록: 본 문서 하단 또는 별도 시험 기록 파일에 일시·환경·판정·로그 경로를 남긴다.

> 실제 설비 시험은 사람의 별도 승인 후에만 수행한다. 승인 전에는 Equipment Simulator만 사용한다.

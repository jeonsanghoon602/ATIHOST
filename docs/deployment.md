# Host Simulator 설치 및 실행 설명서 (HOST-011)

이 문서는 ATIHOST Host Simulator를 개발 PC 외의 다른 Windows PC에 배포하여 실행하기 위한 절차를 설명한다. 실제 설비 제어 시험은 반드시 사람의 별도 승인 후 수행한다.

## 1. 대상 환경

- OS: Windows 10 이상 (x64 권장)
- Runtime: .NET Framework 4.7.2 이상 (Full)
- Platform Target: x64
- 네트워크: Equipment 또는 Equipment Simulator와 HSMS(TCP) 연결 가능

## 2. 사전 점검 — .NET Framework 4.7.2 설치 여부

깨끗한 시험 PC에서 아래 스크립트로 런타임 설치 여부를 먼저 확인한다.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\check-dotnet472.ps1
```

- 종료 코드 `0`: 4.7.2 이상 설치됨 → 실행 가능
- 종료 코드 `1`: 미설치 또는 하위 버전 → [.NET Framework 4.7.2 런타임](https://dotnet.microsoft.com/download/dotnet-framework/net472) 설치 후 재확인

프로그램 자체도 시작 시 런타임을 검사하여, 4.7.2 이상이 감지되지 않으면 경고 메시지를 표시하고 이벤트 로그에 기록한다(실행은 차단하지 않음).

## 3. Release 패키지 빌드

개발 PC에서 Release(x64) 빌드를 수행한다.

```powershell
dotnet restore HostSimulator.sln
```

```powershell
dotnet build HostSimulator.sln -c Release -p:Platform=x64 --no-restore -m:1
```

배포 산출물은 아래 폴더에 생성된다.

```text
HostSimulator.App\bin\x64\Release\net472\
```

이 폴더 전체를 시험 PC로 복사한다. 실행 파일은 `HostSimulator.App.exe`이다.

포함 파일(대표):

- `HostSimulator.App.exe` 및 의존 DLL
- `HostSimulator.App.exe.config` (기본 설정)
- `profiles.json` (Equipment Profile)
- `scenarios\` (Scenario 파일)

## 4. 실행 파일 버전 확인

- 실행 후 상단 상태 바 오른쪽에 `v<버전> (x64)` 형식으로 버전과 비트 수가 표시된다.
- 시작 시 이벤트 로그에도 버전·비트 수·감지된 .NET Release 값이 기록된다.
- 파일 속성에서도 버전 확인이 가능하다(파일 버전/제품 버전).

버전 값은 `HostSimulator.App.csproj`의 `<Version>`/`<FileVersion>`에서 관리하며, 배포 빌드마다 올린다.

## 5. 기본 설정 (`HostSimulator.App.exe.config`)

`appSettings` 키로 동작을 조정한다. 값이 없으면 아래 기본값이 적용된다.

| 키 | 기본값 | 설명 |
| --- | --- | --- |
| `LogDirectory` | `logs` | 로그 저장 폴더 |
| `ProfilesPath` | `profiles.json` | Equipment Profile 파일 경로 |
| `ScenariosDirectory` | `scenarios` | Scenario 파일 폴더 |
| `ScenarioResultsDirectory` | `logs\scenario-results` | Scenario 결과 저장 폴더 |
| `MonitorMaxRows` | `2000` | 모니터 화면에 유지하는 최대 메시지 행 수 |
| `EventLogMaxRows` | `5000` | 이벤트 로그 화면에 유지하는 최대 행 수 |
| `LogMaxFileSizeMB` | `10` | 로그 파일 1개 최대 크기(MB). 초과 시 인덱스 파일로 분할. `0`이면 분할 안 함. 허용 범위 `0`~`1048576`(1 TiB) |
| `LogRetentionDays` | `30` | 로그 보관 기간(일). 초과한 파일 삭제. `0`이면 삭제 안 함. 허용 범위 `0`~`36500`(약 100년) |
| `LogMaxTotalSizeMB` | `1024` | 로그 스트림 전체 최대 크기(MB). 초과 시 오래된 파일부터 삭제. `0`이면 제한 없음. 허용 범위 `0`~`1048576`(1 TiB) |

> 범위를 벗어나거나 숫자가 아닌 값은 로그 유실이나 오버플로를 막기 위해 무시하고 위의 기본값으로 되돌린다.

## 6. 로그 보관 정책

- 로그는 `LogDirectory`에 일자별 파일로 저장된다.
  - 이벤트 로그: `yyyyMMdd.log`
  - 메시지 로그: `secs2_yyyyMMdd.log`
  - Scenario 결과: `logs\scenario-results\`
- 파일 크기가 `LogMaxFileSizeMB`를 넘으면 같은 날짜의 인덱스 파일(`yyyyMMdd.1.log`, `yyyyMMdd.2.log`, ...)로 자동 분할된다.
- `LogRetentionDays`보다 오래된 파일은 삭제된다.
- 로그 스트림 전체 크기가 `LogMaxTotalSizeMB`를 넘으면 매 기록이 성공한 **직후** 오래된(롤링된/지난 날짜) 파일부터 삭제된다. 정리는 쓰기 성공 후에만 실행되므로, 쓰기가 실패해도 기존 로그를 삭제하지 않는다.
- **현재 기록 중인 파일은 삭제하지 않는다.** 따라서 **롤링(`LogMaxFileSizeMB`)이 꺼져 있으면 현재 파일 하나가 총량 한도와 무관하게 계속 커질 수 있다.** 같은 날짜의 로그까지 총량 한도로 묶으려면 `LogMaxFileSizeMB`를 `LogMaxTotalSizeMB`보다 작게 설정해 파일이 분할되도록 한다(그래야 지난 분할 파일이 삭제되어 총량이 유지된다).
- 이벤트 로그와 메시지 로그는 서로의 파일을 삭제하지 않는다.

## 7. 실행 및 종료

1. `HostSimulator.App.exe` 실행
2. Equipment Profile 선택 → Connect → Establish Comm → Online
3. 수동 메시지 전송 또는 Scenario 실행으로 검증
4. 종료 시 대기 중인 로그가 자동으로 저장된다. 디스크 지연 등으로 저장이 제한 시간 내에 끝나지 않으면 경고 메시지로 미저장 로그 수를 안내한다.

## 8. 관련 문서

- [실제 설비 시험 체크리스트](./equipment-test-checklist.md)
- [비정상 시험 매트릭스](./abnormal-test-matrix.md)
- [알려진 제약과 잔여 위험](./known-limitations.md)
- [Host Simulator WPF 화면 사용법](./host-ui.md)
- [자동 Scenario Runner 사용법](./scenario-runner.md)

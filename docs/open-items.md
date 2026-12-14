# HOST-001 미확정 항목 목록

## 1. 개요

이 문서는 HOST-001 요구사항 및 설비 사양 정리 과정에서 확정하지 못한 항목을 관리한다. 각 항목은 확인 담당자와 예상 확인 시점을 기록하여 후속 작업(HOST-002, HOST-003)이 추가 추정 없이 시작할 수 있도록 한다.

## 2. 미확정 항목

### 2.1 설비 사양 관련

| ID | 항목 | 현재 상태 | 확인 담당자 | 예상 확인 시점 | 영향 범위 |
|----|------|-----------|------------|----------------|-----------|
| OI-001 | Interface Specification 확보 | 미확보 | 설비 담당자 / PM | HOST-002 시작 전 | 전체 메시지 카탈로그, CEID/VID/ALID/RCMD 확정 |
| OI-002 | Host/Equipment Active/Passive 역할 | 미확정 | 설비 담당자 | Interface Specification 확보 시 | HSMS 연결 방향, Equipment Profile 설정 |
| OI-003 | Equipment IP, Port | 미확정 | 네트워크/설비 담당자 | 실제 설비 시험 전 | Equipment Profile 설정 |
| OI-004 | Device ID / Session ID | 미확정 | 설비 담당자 | Interface Specification 확보 시 | HSMS Select, 메시지 교환 |

### 2.2 메시지 관련

| ID | 항목 | 현재 상태 | 확인 담당자 | 예상 확인 시점 | 영향 범위 |
|----|------|-----------|------------|----------------|-----------|
| OI-005 | CEID 목록 및 의미 | TBD | 설비 담당자 | Interface Specification 확보 시 | S6F11 처리, Event Report 해석, 시험 Scenario |
| OI-006 | RPTID 및 VID 연결 관계 | TBD | 설비 담당자 | Interface Specification 확보 시 | Report Data 해석, 메시지 카탈로그 |
| OI-007 | VID Data Type | TBD | 설비 담당자 | Interface Specification 확보 시 | 메시지 Encode/Decode |
| OI-008 | ALID 목록 및 Alarm 조건 | TBD | 설비 담당자 | Interface Specification 확보 시 | S5F1/S5F2 처리 |
| OI-009 | RCMD 및 Parameter 목록 | TBD | 설비 담당자 | Interface Specification 확보 시 | S2F41/S2F42 처리, Remote Command 검증 |
| OI-010 | 설비별 Timeout 값 (T3/T5/T6/T7/T8) | SEMI 표준 기본값 사용 중 | 설비 담당자 | Interface Specification 확보 시 | Timeout 처리, 재접속 정책 |

### 2.3 환경 관련

| ID | 항목 | 현재 상태 | 확인 담당자 | 예상 확인 시점 | 영향 범위 |
|----|------|-----------|------------|----------------|-----------|
| OI-011 | 대상 PC Windows 버전 | 미확정 | 배포 담당자 | 배포 계획 수립 시 | .NET Framework 호환성 |
| OI-012 | x86/x64 Platform Target | **확정: x64** | 통신 SDK/배포 담당자 | HOST-003 SDK PoC에서 확정 | 빌드 설정, 배포 패키지 |
| OI-013 | Equipment Simulator 선정 | **확정: Root_ROE2.exe (HOST-003 최종 로컬 시험용)** | 개발팀 | HOST-003 SDK PoC에서 확정 | SDK PoC, 자동 시험 환경 |

### 2.4 개발 관련

| ID | 항목 | 현재 상태 | 확인 담당자 | 예상 확인 시점 | 영향 범위 |
|----|------|-----------|------------|----------------|-----------|
| OI-014 | Secs4Net 2.4.4 vs 상용 SDK 결정 | **확정: Secs4Net 2.4.4** | 개발팀 / PM | HOST-003 SDK PoC에서 확정 | Protocol 계층 전체 |
| OI-015 | Scenario 파일 형식 (YAML/JSON) | 미확정 | 개발팀 | HOST-009 시작 전 | Scenario Runner |

## 3. 해결 프로세스

1. 미확정 항목을 발견하면 이 문서에 추가한다.
2. 확인 담당자에게 확인을 요청한다.
3. 확인이 완료되면 상태를 "확정"으로 변경하고 확정 값을 기록한다.
4. 관련 문서(요구사항, 메시지 카탈로그, 상태 전이, 시험 Scenario)를 업데이트한다.

## 4. 확정 이력

| 날짜 | ID | 확정 내용 | 확인자 |
|------|------|-----------|--------|
| 2026-11-04 | OI-012 | x64 Platform Target 확정 (HOST-003 SDK PoC) | 개발팀 |
| 2026-11-04 | OI-013 | XGem300Pro로 예비 시험 후 최종 로컬 시험용 Equipment Simulator를 Root_ROE2.exe로 변경. Host=Active, IP=127.0.0.1, Port=6000, Device ID=1 | 사용자 / 개발팀 |
| 2026-11-04 | OI-014 | Secs4Net 2.4.4 선정 확정 (HOST-003 SDK PoC, docs/secs4net-sdk-evaluation.md 참조) | 개발팀 |

## 5. HOST-008 반영 현황

출처: `SUN2 micron DQ.xls` (2026-12-07 변경본) → `scripts/export_catalog.ps1` → `HostSimulator.Infrastructure/Catalog/sun2-micron.catalog.json`

| ID | 상태 | 내용 |
|----|------|------|
| OI-005 | 반영 | CEID 155개 (CEID 100000, 200000, 300000은 이름이 같은 행이 중복되어 병합) |
| OI-006 | 반영 | RPTID 33개와 VID 연결 |
| OI-007 | 반영 | VID 383개와 Data Type (SV/DVVAL/ECV 시트) |
| OI-008 | 반영 | ALID 178개와 Category, Text, Enabled (Alarm 시트) |
| OI-009 | **미확정** | 워크북에 RCMD/Parameter 정의가 없어 `remoteCommands`가 비어 있다. 사양 확보 후 JSON에 추가한다. |
| OI-016 | **미확정** | Host의 동적 Report 연결(S2F33/S2F35) 사용 여부. 현재는 카탈로그 기본 연결에 없는 RPTID가 오면 S6F11을 오류로 보고 응답하지 않는다. |
| OI-017 | **확인 필요** | 장비 주도 S1F13/S1F1에 대한 Host 응답 본문. 워크북에 메시지 구조 정의가 없어 SEMI E5 관례(S1F2 = L:0, S1F14 = L:2 {COMMACK=0, L:0})를 적용했다. Host가 거절(COMMACK=1)해야 하는 조건도 미정. |

시뮬레이터 확인: `HostSimulator.Poc catalog 127.0.0.1 6000 active 1` (루프백 주소만 허용)

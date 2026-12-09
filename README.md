<div align="center">

<img src="docs/assets/hero.svg" alt="FpProxyManager — impersonate-proxy manager" width="100%">

<br>

![version](https://img.shields.io/badge/version-v1.0-C8F55A?style=for-the-badge&labelColor=0d1117)
![stack](https://img.shields.io/badge/.NET_8-WinForms_·_WebView2-512BD4?style=for-the-badge&logo=dotnet&logoColor=white&labelColor=0d1117)
![exe](https://img.shields.io/badge/single_exe-self--contained-5CD6FF?style=for-the-badge&labelColor=0d1117)
![selftest](https://img.shields.io/badge/selftest-59%2F0-A98BFF?style=for-the-badge&labelColor=0d1117)

**Burp가 Java가 아니라 Chrome처럼 보이게 — 그 업스트림 프록시를 켜고 · 지키고 · 지켜보는 앱**<br>
impersonate-proxy(127.0.0.1:8090)를 트레이에 상주시키고, 실제로 어떤 호스트가 경유하는지 한 화면에 보여 줍니다.

</div>

<img src="docs/assets/divider.svg" width="100%" alt="">

## 🔄 왜 필요한가

<img src="docs/assets/flow.svg" alt="Burp direct: Java TLS fingerprint → 403 · via impersonate-proxy: Chrome JA4 + H2 → 200" width="100%">

> Burp는 브라우저 UA를 그대로 넘기지만 TLS 핸드셰이크는 **JDK** 것입니다(JA4 `t13d4913h2`, 49개 cipher, GREASE 없음).
> Cloudflare·봇 탐지는 "UA는 Chrome인데 TLS는 Java"라는 불일치를 보고 **403**을 돌려줍니다.
> Burp의 **Upstream proxy servers** 규칙으로 대상 호스트만 impersonate-proxy로 보내면, 프록시가 Chrome 지문(JA4 `t13d1516h2` + H2 SETTINGS)으로 다시 핸드셰이크해 **200**이 됩니다.

<img src="docs/assets/divider.svg" width="100%" alt="">

## 🖥 화면

<img src="docs/assets/screenshot.png" alt="FpProxyManager main window" width="100%">

| 영역 | 보여주는 것 |
|---|---|
| **STATUS** | RUNNING · STOPPED · FOREIGN · HASH · CONFIG, listen 주소 · preset · uptime, Start / Stop / Restart |
| **KPI** | CONNECT 수(분당 스파크라인) · h2 비율(리퀴드 게이지) · 오류 · 호스트. 숫자는 **오도미터**로 굴러가며, 바뀌는 자리만 연두색으로 물듭니다 |
| **흐름도** | Burp → 프록시 → 상위 호스트 5개. CONNECT 한 건마다 **혜성 패킷**이 지나가고, 배경 **플렉서스 메쉬**가 도착한 호스트 주변에서 빛납니다 |
| **라우팅** | Burp upstream 규칙 ∪ 실제 경유 호스트. 호스트별 **LED 도트 미터**(점유율 · 오류 비중), 30분 무트래픽이면 흐려짐 |
| **로그** | `stderr.log` tail, 전체 / CONNECT / 오류 필터, 새 줄은 타자기처럼 |
| **설정 드로어** | 프로세스 상세(PID · exe · SHA-256 · yaml), watchdog, 로그온 자동실행, 경로 |

> [!NOTE]
> **닫기 = 트레이로.** ✕를 눌러도 앱은 트레이에 남고, 프록시는 매니저를 완전히 꺼도 계속 돕니다.

<img src="docs/assets/divider.svg" width="100%" alt="">

## 🚦 상태 판정

<img src="docs/assets/states.svg" alt="--status exit codes 0 running · 1 stopped · 2 foreign · 3 hash · 4 config" width="100%">

포트 `127.0.0.1:8090`을 가진 PID → 그 exe 경로 → **SHA-256**(처음 본 값을 등록, 바뀌면 HASH)으로 판정합니다.
종료는 **등록된 exe 경로와 정확히 같은 프로세스만** 합니다. 이미지 이름으로 일괄 종료하지 않습니다.

| 기능 | 동작 |
|---|---|
| **watchdog** | 사용자가 끄지 않았는데 죽으면 2 · 5 · 15초 백오프로 재기동, 5분 안에 3회 실패하면 멈추고 알림 |
| **정지 의도** | CLI `--stop`과 트레이 인스턴스 watchdog이 엇갈리지 않도록 프로세스 간 intent 파일로 공유 |
| **로그온 자동실행** | HKCU Run에 `--tray --start` 등록 (관리자 권한 불필요) |

<img src="docs/assets/divider.svg" width="100%" alt="">

## ⌨️ CLI

```powershell
FpProxyManager.exe                    # 창 열기
FpProxyManager.exe --tray [--start]   # 트레이로 시작 (--start: 프록시도 기동)
FpProxyManager.exe --start | --stop | --restart   # 창 없이 실행 후 종료
FpProxyManager.exe --status [--json]  # exit 0 running · 1 stopped · 2 foreign · 3 hash · 4 config
FpProxyManager.exe --selftest         # 파서 · 규칙 매칭 · 내장 리소스 · 포트 판정 자체 점검
```

<details>
<summary><b>🎛 모션과 RDP 성능</b> — 원격 데스크톱에서도 가볍게</summary>

<br>

RDP + WebView2에서는 애니메이션이 하나라도 돌면 매 프레임 창 전체가 소프트웨어로 합성됩니다. 그래서

- 상시 루프(오브 · 링 · 행진선 · 광택 · 커서 …)와 캔버스 배경(성운 · 메쉬)은 **12fps 공용 시계 하나**에 묶여 같은 프레임에 바뀝니다
- 블러 · 드롭섀도 필터를 쓰지 않습니다. 성운은 1/4 해상도 캔버스를 늘려 그립니다
- 정지 · 설정 오류 · `prefers-reduced-motion`이면 한 장면 그린 뒤 **다시 그리지 않습니다**. 창이 숨겨지면 시계도 멈춥니다

모션 그룹을 끄려면 환경 변수 `FPPM_FX`를 씁니다(성능 분류용).

```
FPPM_FX=all
FPPM_FX=nebula,mesh          # nebula · edge · shine · orb · march · halo · liquid · caret · mesh · glow
FPPM_FX=only:orb,march       # 이것만 남기고 전부 끄기
```

</details>

<img src="docs/assets/divider.svg" width="100%" alt="">

## 🧱 구조

<table>
<tr>
<td width="33%" valign="top">

**⚙️ Stack**

.NET 8 WinForms 셸
WebView2 화면(`ui/index.html`)
exe에 내장 → `https://app.local/`

</td>
<td width="33%" valign="top">

**💾 Data**

`%LocalAppData%\FpProxyManager`
settings.json · manager.log
intent · fonts · WebView2

</td>
<td width="33%" valign="top">

**🔤 Fonts**

Noto Sans KR 400/500/600
IBM Plex Mono · Plex Sans KR
모두 SIL OFL (`ui/fonts/OFL-*`)

</td>
</tr>
</table>

| 파일 | 역할 |
|---|---|
| `Engine.cs` | 상태 스냅샷 · watchdog · 백오프 · intent |
| `ProxyProcess.cs` | 기동 / 종료 (파이프를 잡지 않음 · job breakaway로 매니저와 수명 분리) |
| `Runner.cs` | Engine 호출을 백그라운드 워커 하나로 직렬화 (Start는 LISTEN까지 최대 ~8초 대기) |
| `Probes.cs` | 포트 소유 PID · exe 경로 · SHA-256 · `pentest.yaml` 핵심 키 |
| `BurpRules.cs` | Burp UserConfig의 upstream 규칙 읽기 |
| `LogTail.cs` | `stderr.log` 증분 읽기 · 줄 분류 |
| `MainForm.cs` · `Tray.cs` | 크롬리스 WebView2 창 · 트레이 메뉴 |
| `UiFont.cs` · `UiResource.cs` | 트레이용 내장 폰트 로드 · 내장 UI 리소스 맵 |
| `mockup/` | 디자인 시안(단독 html). 폰트 후보 비교용 `mockup/fonts/`는 리포에 넣지 않았습니다 |

### 빌드

```powershell
dotnet publish -c Release -o publish
.\publish\FpProxyManager.exe --selftest
```

단일 파일 self-contained(win-x64) exe가 나옵니다. 배포용 exe는 [Releases](../../releases)에 있습니다. 실행에는 WebView2 런타임이 필요합니다(Windows 11 기본 포함).

<div align="center">

<sub>impersonate-proxy 본체는 이 리포에 없습니다. 이 앱은 <code>fp-proxy</code> 폴더의 실행 파일을 띄우고 지켜보기만 합니다.</sub>

<img src="docs/assets/divider.svg" width="100%" alt="">

</div>

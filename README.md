# Bash Dock

<img src="icon.png" width="96" align="right">

Git Bash 창 여러 개를 한 창 안에 바둑판으로 모아 주는 Windows 앱. 모은 창은 작업 표시줄에 Bash Dock 하나로만 보이고, 함께 최소화·복원된다.

![Git Bash 창 5개를 모은 Bash Dock](docs/screenshot.png)

## 설치

1. [Releases](../../releases/latest)에서 `BashDock.exe`를 받는다.
2. 원하는 폴더에 두고 실행한다. 설치 과정은 없다.

서명되지 않은 exe라 처음 실행할 때 Windows SmartScreen 경고가 뜰 수 있다. "추가 정보" → "실행"을 누르면 된다.

필요한 것:

- [Git for Windows](https://gitforwindows.org/)가 기본 위치(`C:\Program Files\Git`)에 설치되어 있어야 한다. `+ Git Bash` 버튼이 `C:\Program Files\Git\git-bash.exe`를 실행한다.
- .NET Framework 4 (Windows 10·11에는 기본으로 들어 있다)

## 사용법

- **새 창 넣기:** 위쪽 `+ Git Bash`를 누르면 홈 폴더에서 시작하는 Git Bash가 열리고 바로 들어온다.
- **열린 창 넣기:** 이미 열린 Git Bash 창의 제목 표시줄을 잡아 Bash Dock 안에 놓는다. 끄는 동안 들어갈 칸이 파랗게 보이고, 놓은 칸에 들어간다.
- **순서 바꾸기:** 안의 창을 다른 칸으로 끌어다 놓는다.
- **빼기:** 안의 창을 Bash Dock 밖으로 끌어다 놓는다. 작업 표시줄에도 다시 따로 보인다.
- **배치:** 창 수에 맞춰 바둑판으로 나눈다(4개는 2×2, 5개는 위 3개·아래 2개).
- **창 크기:** 가장자리를 끌어 크기를 바꾸고, 위쪽 막대를 두 번 누르거나 □ 버튼으로 화면 가득·원래 크기를 오간다.
- **Agent Time:** 위쪽 막대 오른쪽에 Bash Dock에 넣은 Git Bash 창 안의 Claude Code 세션이 일한 시간을 `Today`(오늘)와 `Total`(누적)로 보여 준다. 세션마다 질문·도구 결과부터 답을 끝낼 때까지를 일한 시간으로 세고, 여러 세션과 서브에이전트의 시간은 더한다(3개가 1시간씩 일하면 3시간). 15분 넘게 기록이 없던 구간은 빼고, 창을 넣은 뒤부터만 센다. 1분마다 갱신하며 누적값은 `%APPDATA%\BashDock\agent-time.txt`에 날짜별로 저장한다.
- **닫기:** Git Bash 창을 닫으면 남은 창끼리 다시 나눈다. Bash Dock을 닫으면 모았던 창은 끄지 않고 처음 자리와 크기로 돌려놓는다.

![여러 작업을 띄운 모습(일부 내용은 가림)](docs/screenshot-work.png)

## 소스에서 빌드

```
build.cmd                    # BashDock.cs → BashDock.exe (.NET Framework 4 의 csc.exe 사용)
BashDock.exe --selftest      # 바둑판 배치·이벤트 훅·Agent Time 계산 확인, 통과하면 종료 코드 0
powershell -File make-icon.ps1   # 아이콘(BashDock.ico)을 다시 그린다
```

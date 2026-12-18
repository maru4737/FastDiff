# FastDiff

수만 줄짜리 텍스트도 멈추지 않는 가벼운 Windows 텍스트 비교(diff) 도구입니다.
WinForms + WebView2 위에 HTML 화면을 올린 단일 exe 입니다.

## 특징

- **빠른 비교**: patience 앵커 + Myers 알고리즘을 Web Worker 에서 실행 (10만 줄 약 50ms)
- **가상 스크롤**: 화면에 보이는 줄만 그려서 수십만 줄도 부드럽게 스크롤
- **좌우 비교 화면**: 수정(파랑) / 삭제(빨강) / 추가(초록), 줄 안의 바뀐 단어 강조
- **변경 위치 스크롤바**: 오른쪽 막대에 변경 위치 표시, 누르면 그 변경으로 이동
- **직접 편집**: 입력·한글 입력·줄바꿈·Ctrl+Z/Y, Ctrl+S 저장(원래 인코딩·줄바꿈 유지)
- **복사/붙여넣기**: Ctrl+A 는 한쪽만 전체 선택, 빈 쪽에서 Ctrl+V 로 바로 붙여넣기
- **옵션**: 공백 무시, 대소문자 무시, JSON 정리(파싱 없이 들여쓰기만 → 큰 숫자 원문 유지), 변경만 보기, 가로 스크롤 동기화
- **인코딩 자동 판별**: UTF-8 / UTF-8 BOM / UTF-16 / CP949
- 검색(Ctrl+F), 글자 크기(Ctrl+휠), 다크 테마

## 사용법

- 파일 두 개를 창이나 exe 아이콘에 끌어다 놓으면 왼쪽/오른쪽에 하나씩 들어갑니다.
- 명령줄: `FastDiff.exe a.txt b.txt`
- 파일 이름을 클릭하면 표시 이름을 바꿀 수 있습니다.

| 키 | 동작 |
| --- | --- |
| F8 / Shift+F8 (Alt+↓ / Alt+↑) | 다음 / 이전 변경 |
| Ctrl+F, F3 | 검색 |
| Ctrl+A | 현재 쪽 전체 선택 |
| Ctrl+Z / Ctrl+Y | 되돌리기 / 다시 실행 |
| Ctrl+S | 저장 |
| F5 | 파일 다시 읽기 |
| Ctrl+휠, Ctrl+= / Ctrl+- | 글자 크기 |

## 빌드

요구 사항: .NET 8 SDK, Microsoft Edge WebView2 런타임(Windows 10/11 기본 포함)

```powershell
dotnet publish -c Release -o publish
```

`publish\FastDiff.exe` 하나로 실행됩니다(self-contained, 런타임 설치 불필요).
프로젝트 폴더에 `app.ico` 를 두면 exe 아이콘으로 쓰고, 없으면 기본 아이콘입니다.

## 구조

- `MainForm.cs` — WebView2 호스트. 파일 읽기(인코딩 판별)·저장·클립보드·창 제목
- `web/index.html` — 비교 엔진과 화면 전체 (exe 에 내장, 메모리에서 제공)

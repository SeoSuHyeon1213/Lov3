# 게임 UI 글꼴 출처·배포 조건

| 파일 | 글꼴 | 버전 | 출처 | 라이선스 |
|---|---|---|---|---|
| Pretendard-Medium.ttf | Pretendard Medium | 1.309 | https://github.com/orioncactus/pretendard (제작 Kil Hyung-jin, 이 PC에 설치된 원본 파일을 변경 없이 복사) | SIL Open Font License 1.1 (`OFL-Pretendard.txt`) |
| Pretendard-Bold.ttf | Pretendard Bold | 1.309 | 같음 | 같음 |

- OFL 1.1: 게임에 포함·재배포·판매 가능. 글꼴 파일만 따로 판매 금지, 수정본에는 예약 이름 'Pretendard' 사용 금지, 배포본에 저작권 고지와 라이선스를 함께 둔다(이 폴더의 `OFL-Pretendard.txt`가 Resources로 빌드에 포함된다). 앱 정보·크레딧 화면에 고지를 노출하는 일은 출시 전에 남아 있다.
- 글꼴 내부 메타데이터(name 13·14)에도 OFL 1.1 고지가 들어 있다.
- 이전에 쓰던 `LegacyRuntime.ttf`(Unity 내장)는 한글 글리프가 없어 기기 시스템 글꼴 대체에 의존했다. 글꼴을 찾지 못하면 UiKit이 LegacyRuntime으로 되돌아간다.

# GPT·Claude 협업 절차

1. **GPT 지휘** — 기획과 현재 변경 상태를 확인한다. 지시서에 목표, 수정 범위, 참고 자료, 완료 조건, 검증 방법을 적는다.
2. **이미지와 디자인 인계** — Claude가 필요한 이미지의 용도, 구도, 비율을 전달한다. GPT가 제작한 원본을 공유하고 실제 파일 경로와 사용 위치를 지시서에 적는다. Claude가 레이아웃과 게임 내 적용을 맡는다.
3. **Claude 구현** — 현재 세션의 Orca 실행 파일로 `orca skills get orchestration`을 확인한다. 아래 예시는 실행 파일이 `orca`이고 현재 Orca 작업공간이 Lov3 작업공간일 때 적용한다.

   ```powershell
   orca orchestration worker-start --environment local --worktree current --agent claude --spec-file <작업지시서>
   ```

4. **GPT 검수** — 워커 보고와 실제 diff를 대조한다. 코드 경계값, 기존 동작, 필요한 테스트 근거를 확인한다. 화면 작업은 목표 화면 비율별 결과를 검토한다. 결함은 기존 Dispatch에 재작업으로 전달한다.
5. **완료 기록** — [CHECKLIST.md](CHECKLIST.md)에 실제 검증 결과와 남은 항목을 기록한다. 여러 작업이 같은 Unity 씬, 프리팹, 에디터 인스턴스를 사용하는 경우 순서대로 진행한다.

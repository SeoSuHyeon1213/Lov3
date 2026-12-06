"""EDM 후렴 난이도별 채보 생성기(2026-12-04).

박 격자: edm.json의 beats(싱크 검수 −20ms 반영, 템포 흔들림 포함). 마디 = beats[30 + 4·bar]부터 4박, 16분 step 0~15.
열: a=-0.75, b=-0.25, c=0.25, d=0.75. 같은 step에 열 두 개 = 동시치기.
음악 근거(분석, Reviews/edm_chorus_analysis.txt):
  드롭 A bar 0~7, 드롭 B bar 8~15(4마디 리프 ×2), 빌드 bar 16~19(4분 스탭·킥 롤), 마지막 강박 bar 20 step 0.
  킥은 드롭 내내 4분, 클랩·스네어는 step 0·8, 저역 뒷박(8분)은 리프에 따라, 화음 전환은 아래 표시.
쉬움 = 킥·클랩(4분 강박) 중심, 어려움 = 공통 강박(4분) + 저역 8분 뒷박 + 화음 전환(신스 어택) 동시치기.
반복 구절(A1↔A2, B1↔B2)은 같은 손 이동(같은 열 순서)으로 둔다.
"""
import json, sys
path = sys.argv[1]
d = json.load(open(path, encoding='utf-8'))
b = d['beats']
COL = {'a': -0.75, 'b': -0.25, 'c': 0.25, 'd': 0.75}

def t(bar, step):
    i = 30 + 4 * bar + step // 4
    q = (step % 4) / 4
    return round(b[i] + q * (b[i + 1] - b[i]), 4)

def bars(spec):
    """spec: {bar: "step:cols step:cols ..."}"""
    notes = []
    for bar, s in spec.items():
        for tok in s.split():
            st, cols = tok.split(':')
            for c in cols:
                notes.append({'t': t(bar, int(st)), 'x': COL[c]})
    return notes

# ---------------- 쉬움: 킥·클랩 ----------------
A_easy = {0: "0:d 8:a", 1: "0:c 8:b", 2: "0:d 8:a 12:b"}
B_easy = {0: "0:a 8:d", 1: "0:c 8:b 12:c", 2: "0:a 8:d"}
easy = {-1: "0:b"}
for k, v in A_easy.items(): easy[0 + k] = v; easy[4 + k] = v          # A1 = A2 (bar 0~2 = 4~6)
easy[3] = "0:c 8:b 12:c"        # 화음 D→C/G 기미(beat 3)와 4박 킥
easy[7] = "4:c 12:a"            # 필: 스네어(beat 2), F 스탭(beat 4)
for k, v in B_easy.items(): easy[8 + k] = v; easy[12 + k] = v         # B1 = B2 (bar 8~10 = 12~14)
easy[11] = "0:c 8:b 12:d"       # C 스탭(beat 4)
easy[15] = "0:c 12:a"           # 라이저, F 스탭(beat 4)
easy[16] = "0:a 4:b 8:c 12:d"   # 빌드: 4분 스탭
easy[17] = "0:d 4:c 8:b 12:a"
easy[18] = "0:a 4:b 8:c 12:d"
easy[19] = "0:c 4:b 8:a 12:d"   # C 스탭(beat 4)
easy[20] = "0:b"                # 마지막 강박(D)

# ---------------- 도입 익히기(2026-12-05, 쉬움·어려움 공통 정박) ----------------
# 음원(Unity 디코딩, 박별 대역 세기): bar -5 = 140.80 가벼운 킥+매 박 클랩·하이햇, bar -4 첫 박 142.397 스네어 강세 뒤 킥 빠짐,
# bar -4~-1 = 킥 없는 빌드(매 박 클랩·하이햇, 정박이 뒷박보다 7~10dB 큼), 148.6 킥 픽업 → bar 0 드롭.
# 순서: 한 열 탭(2박 간격) → 인접 열 연속 탭 오른쪽 → 왼쪽 → 방향 전환. 후렴의 같은 동작: 쉬움 bar 1 step 8~ (b→c), bar 3 b→c→d,
# 빌드 bar 16~17 a→b→c→d→d→c→b→a(한 방향 연속 + 방향 전환). 기존 147.197 b(bar -1 step 0)는 그대로 쓴다.
INTRO = {
    -5: "0:c 8:c",          # 탭: 같은 열
    -4: "0:b 8:b",          # 탭: 옆 열로 옮김(142.397 스네어 강세)
    -3: "0:a 4:b 8:c",      # 인접 열 연속 탭 → 오른쪽
    -2: "0:d 4:c 8:b",      # 인접 열 연속 탭 ← 왼쪽
    -1: "0:b 4:c 8:b",      # 방향 전환(b→c→b), 147.197 b = 기존 노트
}
easy.pop(-1)
easy.update(INTRO)

# ---------------- 어려움: 공통 4분 + 뒷박 + 화음 전환 ----------------
hard = dict(INTRO)              # 도입: 쉬움과 같은 공통 정박(쉬움 ⊂ 어려움 유지)
A1 = {
    0: "0:ad 4:c 8:b 12:c 14:d",                 # 드롭(화음 동시치기), 4박 뒤 뒷박
    1: "0:a 4:b 8:c 10:d 12:c 14:b",              # 저역 뒷박 3·4박
    2: "0:a 2:b 4:c 6:d 8:c 10:b 12:a 14:b",      # 구르는 8분 베이스
    3: "0:c 4:d 6:c 8:b 10:c 12:b 14:a",
}
for k, v in A1.items(): hard[k] = v
hard[4] = A1[0]                                    # A2 = A1 (같은 손 이동)
hard[5] = "0:a 4:b 6:a 8:c 10:d 12:c 14:b"        # bar 1과 같은 이동 + 6(이 마디는 구르는 베이스)
hard[6] = A1[2]
hard[7] = "0:c 4:b 6:c 8:d 12:ad"                 # 필 + F 스탭 동시치기
B1 = {
    0: "0:ad 2:c 4:b 8:ad 12:c",                  # D→A 전환(beat 3) 동시치기
    1: "0:b 4:c 8:b 12:c",                        # 16분 당김 베이스 → 4분 지그재그
    2: "0:a 2:b 4:c 6:d 8:c 10:b 12:a 14:b",      # 구르는 8분(드롭 A와 같은 이동)
}
for k, v in B1.items(): hard[8 + k] = v; hard[12 + k] = v                # B1 = B2 (bar 8~10 = 12~14)
hard[14] = "0:a 2:b 4:c 8:c 12:a 14:b"            # 전환(라이저): bar 10과 같은 열, 구르는 베이스(6·10)는 없음
hard[11] = "0:c 2:b 4:a 6:b 8:c 10:b 12:ad"       # C 스탭 동시치기
hard[15] = "0:b 4:c 8:b 12:ad"                    # 라이저 + F 스탭 동시치기
hard[16] = "0:ad 2:c 4:b 8:c 12:b"                # 빌드 첫 박(A→D) 동시치기
hard[17] = "0:d 4:c 6:b 8:a 12:c 14:d"            # 킥 롤(8분으로)
hard[18] = "0:a 4:b 8:c 12:d"                     # 4분 스탭
hard[19] = "0:d 4:c 8:b 12:ad 14:c"               # C 스탭 동시치기 + 롤
hard[20] = "0:ad"                                 # 마지막 강박

out = {'쉬움': sorted(bars(easy), key=lambda n: (n['t'], n['x'])), '어려움': sorted(bars(hard), key=lambda n: (n['t'], n['x']))}
for diff in d['difficulties']:
    diff['notes'] = out[diff['name']]
def win(src, dst, n):
    return {'from': t(src, 0), 'to': t(dst, 0), 'length': round(t(src + n, 0) - t(src, 0) - 0.05, 4)}
# 서클 모드 반복 힌트. 같은 시작점에서는 긴 창 먼저, 안 들어가면 짧은 창. 리듬이 정확히 같은 창만 쓰인다(난이도별로 다를 수 있음).
d['repeats'] = [win(0, 4, 3), win(0, 4, 1), win(1, 5, 1), win(2, 6, 1),
                win(8, 12, 3), win(8, 12, 2), win(8, 12, 1), win(9, 13, 1), win(10, 14, 1)]
d['circleLayout'] = 2  # 서클: 동시치기 겹침 회피(EDM만). 다른 곡은 필드 없음 = 기존 규칙 1
json.dump(d, open(path, 'w', encoding='utf-8'), ensure_ascii=False, indent=4)
print({k: len(v) for k, v in out.items()})

# ギミック生成器 v1 仕様（語彙拡張）

v0（interact → toggle-active、検証済み）の基盤の上に、4パターンを追加する。基盤の規約（行形式・行番号付き全量検証・エラー時はシーン不変・要約レポート・リフレクションで SDK 非依存）は v0 と同一。仕様決定は 2026-11-29（推奨スコープを本人が採用）。

## 1. パターン一覧

| # | 行の形 | 生成スクリプト | 同期 |
|---|---|---|---|
| 1 | `on=interact do=toggle-active [init=on\|off]` | ProtoToggleInteract（v0、無変更） | ManualSync＋同期bool |
| 2 | `on=interact do=set-active value=on\|off [init=]` | ProtoInteractSetActive | 同上 |
| 3 | `on=trigger do=set-active enter=on\|off\|none exit=on\|off\|none [init=]` | ProtoTriggerSetActive | 同上 |
| 4 | `on=interact do=teleport-player` | ProtoInteractTeleport | なし（ローカルのみ） |
| 5 | `on=start do=set-active value=on\|off`（src なし） | なし（シーンへ焼き込み） | 不要（ビルド時点の初期状態） |

## 2. 共通ルール

- `init` の既定：toggle＝on／interact set-active＝value の逆／trigger＝off。
- 状態系パターンは、Apply 時に対象の初期表示状態をシーンへ焼き込む（同期値が届く前の見た目と ClientSim の初期状態を init に一致させる）。レポートに `[initial state baked: on|off]` と出る。
- src と target は同一不可（interact／trigger）。自分を消すと Interact も trigger の exit も受けられなくなるため。
- src 1つに複数ギミック可。ただし同一スクリプト種別は1つまで（フィールド衝突のため2件目は検証エラー）。異なる種別（例：同じ src に toggle と teleport）は共存できる。
- パターンで使わないキー（例：toggle に value）を書くと検証エラー。

## 3. パターン固有の決定

- **set-active（interact）**：押すと value の状態に固定する。すでにその状態でも所有権を取り直して再送する（冪等）。
- **trigger**：ローカルプレイヤーの入退室にのみ反応する（全クライアントが同時に同期を書く競合回避。代償：他人の入室では切り替わらない）。enter／exit の少なくとも一方は on|off が必要。生成器は src の Collider を isTrigger 化し、Collider が無い場合は Renderer の bounds から BoxCollider を追加する（レポートに明記）。zone のオブジェクトはトリガー化により物理的にすり抜けるようになる（プロトタイプ用途では想定内）。
- **teleport-player**：target の位置・向きへ、操作したプレイヤー本人のみを移動（`Networking.LocalPlayer.TeleportTo`）。同期変数なし。
- **start**：Udon を付けず、対象の active 状態をシーンに設定するだけ。初期状態はビルドに含まれるため全員一致が保証される。後から動的に変える仕組みとは別。

## 4. 生成フロー（v0 の教訓を一般化）

スクリプトごとに「.cs 書き出し → プログラムアセット作成 → 配線」の段階制。必要なスクリプトが複数ある場合はまとめて段階を進める。各段階の終わりにウィンドウが次操作を案内する。Program Source が空の既存プロキシは破棄して付け直す回復処理もスクリプト種別ごとに適用。

## 5. 検証サンプルと期待値

配置 `proto-gimmick-room-v1.txt`：cube 8、Total 8、renderers 8、materials 3、外形 W 10.00 × H 1.30 × D 6.00、中心 (5.00, 0.65, 3.00)、Warnings なし。

ギミック `vrc-gimmicks-v1.txt` の期待レポート：
- `g2: interact btn1 -> set-active door1 value=off init=on (ProtoInteractSetActive, ManualSync, synced bool)`（init は value の逆が既定。door1 は初期表示なので焼き込み注記なし）
- `g3: trigger zone1 -> set-active statue1 enter=on exit=off init=off (ProtoTriggerSetActive, ManualSync, synced bool) [initial state baked: off] [collider on src set to trigger]`
- `g4: interact pad1 -> teleport-player dest1 (ProtoInteractTeleport, local only)`
- `g5: start -> set-active secret1 value=off (scene-baked, no Udon)`
- `Gimmicks applied: 4`

ClientSim 確認：g5＝secret1 が最初から見えない／g2＝btn1 を押すと door1 が消え、再押しでも戻らない／g3＝zone1 に入ると statue1 が現れ、出ると消える／g4＝pad1 を押すと dest1 の位置へ移動する。合格範囲はコンパイル・配線・ClientSim まで（同期の実機確認は保留中の扱いに準ずる）。

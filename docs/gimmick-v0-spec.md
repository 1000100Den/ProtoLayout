# ギミック生成器 v0 仕様（最小試作）

決定の経緯は docs/gimmick-dsl-study.md §9。API の確認記録は docs/gimmick-api-research.md。

## 範囲
- 対象：Unity 上でのプロトタイプ制作と、制作したプロトタイプの VRChat へのアップロードまで。
- パターンは1種のみ：`interact → toggle-active ＋ 同期bool`。

## 定義ファイル
- 置き場所・名前：`Assets/ProtoLayout/Definitions/vrc-gimmicks.txt`（vrc- 接頭辞）。
- 書式：`gimmick <id> on=interact src=<配置ID> target=<配置ID> do=toggle-active`
  - src：Interact を受けるオブジェクト（常時アクティブでなければならない）。
  - target：表示切替されるオブジェクト。src と同一は検証エラー（消えたオブジェクトは Interact を受け直せない）。
  - v0 では src 1つにつきギミック1件まで。
  - ID 解決は ProtoLayoutMarker.specId を優先し、無ければシーン内オブジェクト名で引く。
- 検証は配置生成器と同じ作法：全エラーを行番号付きで集め、エラー時はシーンを変更しない。

## 生成・配線
- 生成器：`Assets/ProtoLayout/Editor/ProtoGimmickGenerator.cs`（メニュー Tools/ProtoLayout/Gimmick Generator Window）。SDK 非依存（UdonSharp 呼び出しはリフレクション）。
- UdonSharp スクリプト `ProtoToggleInteract` は生成器内テンプレートから `Assets/ProtoLayout/Udon/ProtoToggleInteract.cs` へ初回 Apply 時に書き出す。その後、対になる UdonSharpProgramAsset（`ProtoToggleInteract.asset`、同一フォルダ・同一ベース名・sourceCsScript リンク）も生成器が作成する。ディスクへ書いただけの .cs にはプログラムアセットが自動生成されないため、この作成が必須（2026-11-28 の実機確認で判明）。フローは「スクリプト書き出し → プログラムアセット作成 → 配線」の最大3段階で、各段階の終わりにウィンドウのレポートが次の操作を案内する。Program Source が空の既存ビヘイビアがある場合は、破棄して付け直す回復処理を行う。
- 配線は公式エディタAPI（UdonSharpUndo.AddComponent / ApplyProxyModifications）をリフレクションで呼ぶ。既に付いている場合は target を更新する（冪等）。
- スクリプトの同期方式：ManualSync、`[UdonSynced] bool _stateOn`（初期値 true）、Interact 時は SetOwner（ローカル）→ 反転 → ApplyState → RequestSerialization、OnDeserialization で ApplyState。Start でも ApplyState を呼び、遅延入室者・初期状態の不整合を防ぐ。

## 検証サンプルと期待値
- 配置：proto-gimmick-room.txt
  - cube 3、Total 3、renderers 3、materials 3（floor・prop・interact）
  - Overall bounds：W 10.00 × H 1.30 × D 6.00、中心 (5.00, 0.65, 3.00)、Warnings なし
  - 内訳：床 x0..10・y0..0.1・z0..6／lamp（絶対 at=(5,0.1,3)）y0.1..1.3／switch1（絶対 at=(1,0.1,1)）
- ギミック：vrc-gimmicks.txt
  - レポートが次と一致すること：
    - `g1: interact switch1 -> toggle-active lamp (ProtoToggleInteract, ManualSync, synced bool)`
    - `Gimmicks applied: 1`
  - シーン確認：switch1 に Udon Behaviour（ProtoToggleInteract）が付き、Target に lamp が入っていること。
  - ClientSim 確認：switch1 をクリックするたびに lamp が表示／非表示に切り替わること。
- 同期の最終確認（アップロード後の実機、可能なら2人）は次段階。本試作の合格は「コンパイル・配線・ClientSim での切替」まで。

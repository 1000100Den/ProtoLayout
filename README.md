# ProtoLayout v1 — 検証手順書

AIと共同でVRChatワールドの初期プロトタイピングを行うための、仮アセット配置ツール。
v1第1弾（2026-11-28）：変数＋式と相対配置 rel= を追加。v1第2弾：グリッド一括配置 grid を追加。仕様は `docs/v1-spec.md`。
定義ファイル（平文テキスト）を書くと、Cube等のプリミティブやPrefabがシーンに配置される。
設計書：`workspace/research_notes/vrchat-world-scenery-placement-20261128-0743/prototype-design.md`

## 受け渡し方式（決定事項）

- 定義ファイルは**対象のUnityプロジェクト内**（`Assets/ProtoLayout/Definitions/`）に置き、受け渡しはチャット経由で固定ファイル名とする。Muse側でもワークスペースにミラー保管する。
- 理由：生成器のエラーは「ファイル名＋行番号」で出るため、プロジェクト内の実ファイルとMuse側の写しが常に一致していることがデバッグの前提になる。
- 継続プロジェクト化（2026-11-28）以降、成果物はGitHubリポジトリ https://github.com/1000100Den/ProtoLayout 経由で受け渡す。定義ファイルもリポジトリ内の `Assets/ProtoLayout/Definitions/` が正本。

## セットアップ（検証用の空プロジェクト）

以下の順序で正確に行うこと。

1. Unity Hubで新規プロジェクトを作成する。
   - Unityバージョン：**2022.3.22f1**
   - テンプレート：3D（Built-in Render Pipeline）
   - プロジェクト名・保存場所は任意（例：ProtoLayoutTest）
2. （ClientSimで確認する場合のみ）Creator Companionでこのプロジェクトに **VRChat SDK - Worlds** を導入する。生成器自体はSDKなしでも動作する。
3. 受け取った `ProtoLayout` フォルダ一式を、プロジェクトの `Assets` フォルダ直下にコピーする。
   - 配置後：`Assets/ProtoLayout/Editor/`、`Assets/ProtoLayout/Runtime/`、`Assets/ProtoLayout/Definitions/` が存在する状態にする。
4. Unityエディタでコンパイルが終わるまで待つ（エラーが出たら、その全文を報告する）。
5. メニュー **Tools → ProtoLayout → Create Default Materials and Registry** を1回実行する。
   - `Assets/ProtoLayout/Materials/` に役割マテリアル7種と、`MaterialRegistry.asset` が作られる。

## 生成の実行

1. メニュー **Tools → ProtoLayout → Generator Window** を開く。
2. Definition欄に `Assets/ProtoLayout/Definitions/proto-room.txt` をドラッグ＆ドロップする（Material Registryは自動で入る。空なら手動で `MaterialRegistry.asset` を指定）。
3. **Generate** ボタンを押す。
4. ウィンドウ下部のReportと、UnityのConsoleを確認する。

## v1の検証（今回の確認対象）

手順は「生成の実行」と同じだが、対象ファイルと期待値が次の通り。

1. まず従来の `proto-room.txt` で Generate し、Reportが下記「期待値」と完全一致すること（v0回帰確認）。
2. 次に Definition欄を `Assets/ProtoLayout/Definitions/proto-room-vars.txt` に差し替えて Generate する。
   - これは同じ部屋を変数＋relだけで書き直した定義で、Reportは proto-room.txt の場合と**完全一致**するのが期待値。
   - ルート名は `__Proto_proto-room-vars` になり、GENERATED行のファイル名も変わるが、それ以外（内訳・Total・renderers・materials・Overall bounds・Warningsなし）は同一。
3. コンパイルエラーが出た場合は、その全文（ログの該当部分）を報告する。
4. （v1第2弾・グリッド）Definition欄を `Assets/ProtoLayout/Definitions/proto-grid.txt` に差し替えて Generate する。
   - 期待値：cube 7件、human 1件、Total objects 8件、renderers 9、distinct materials 3、Overall bounds W 12.00 × H 3.00 × D 6.00・中心 (4.00, 1.50, 1.50)、Warningsなし。
   - 柱が x=0,4,8 × z=0,3 の6点に立っていれば配置も一致。
5. （v1第3弾・ProBuilder形状）Definition欄を `Assets/ProtoLayout/Definitions/proto-shapes.txt` に差し替えて Generate する。前提としてプロジェクトに ProBuilder パッケージが必要。
   - 期待値：cube 1件、stairs 1件、door 1件、Total objects 3件、renderers 3、distinct materials 2、Overall bounds W 10.00 × H 3.10 × D 6.00・中心 (5.00, 1.55, 3.00)、Warningsなし。

## 期待値（サンプル定義 proto-room.txt の場合）

- シーンのルートに `__Proto_proto-room` が作られ、その下にオブジェクトが並ぶ。
- Reportの内訳：cube 10件、human 1件、spawn 1件、Total objects 12件。
- 全体の外形（Overall bounds）：おおよそ W 10.2 × H 3.2 × D 6.2 m（壁の厚み分を含む）。
- 床（濃い灰）の内側に柱2本、奥にステージ、手前に机と椅子、中央付近に青い人型（身長1.7m）、入口側に緑のスポーンマーカーが見える。
- 警告（Warnings）は出ないのが正常。出た場合はその文面を報告する。

## 確認と報告の形式

- 確認はシーンビューでの目視に加え、可能ならClientSim（SDK導入時）でスポーン位置から見た感じも確認する。
- 報告は「期待値と実測値の対比」で行う：
  - Report欄の全文（GENERATED行から末尾まで）
  - シーンビューのスクリーンショット（全体が見える角度）
  - 期待値と違う点があれば、その内容（例：机が壁にめり込んでいる、人型が想定より大きい等）
- 生成し直す場合は、定義ファイルを差し替えて再度 Generate するだけでよい（前回の生成物は自動で置き換わる）。Ctrl+Z 1回で生成前に戻せる。

## その他の操作

- **Clear Generated**：生成ルートごと削除する。
- **Bake / Detach**：生成物のマーカーを外し、通常のシーンオブジェクトとして確定させる（以後、再生成の影響を受けない）。確定した部分を実アセットへ差し替える段階で使う。

## 定義フォーマットの要点

- 1行1オブジェクト。`#` 以降はコメント。
- 座標 `at=` は中心ではなく**足元中心**（床に接する点）。
- 種別：cube / cyl / sphere / prefab / array / grid / human / spawn / note / stairs / door（stairs・door は ProBuilder 必須）。詳細は設計書 §3 と docs/v1-spec.md。
- マテリアルは役割名で指定する：floor（濃い灰）/ wall（明るい灰）/ prop（茶）/ interact（オレンジ）/ trigger（半透明の赤）/ human（青）/ spawn（緑）。
- 検証エラーが1件でもあると、シーンは変更されず、エラーが全件表示される。
- 変数（v1）：`$W=10` のように行頭で定義し、数値の各成分に `$W/2`、`$W+0.2`、`-$D/2-0.05` のような式を書ける。使えるのは数値・`$変数`・`+ - * /`・括弧・単項符号で、式の中に空白は書けない。定義より上で参照すること（前方参照・再定義・0除算は検証エラー）。
- 相対配置（v1）：`rel=<ID>` を付けると `at=` は参照先の足元中心からのオフセットになり、参照先の rotY で回転して解釈される。参照先はその行より上で定義したものに限る。`at=` 省略時はオフセット (0,0,0)。

## ギミック最小試作の検証（vrc-gimmicks.txt）

前提：検証は **VRChat Worlds SDK 3.10.6 が入ったプロジェクト** で行う（ギミックは UdonSharp を使うため、SDK のないプロジェクトでは検証エラーになる）。仕様は docs/gimmick-v0-spec.md、決定の経緯は docs/gimmick-dsl-study.md §9。

1. `Assets/ProtoLayout/Editor/ProtoGimmickGenerator.cs`、`Assets/ProtoLayout/Definitions/proto-gimmick-room.txt`、`Assets/ProtoLayout/Definitions/vrc-gimmicks.txt` をプロジェクトへ入れる。
2. コンパイル完了を待つ（エラーが出たら全文を共有）。
3. 通常の Generator Window で `proto-gimmick-room.txt` を Generate し、Report が次と完全一致することを確認する。
   - cube 3件、Total objects 3件、renderers 3、distinct materials 3、Overall bounds W 10.00 × H 1.30 × D 6.00・中心 (5.00, 0.65, 3.00)、Warningsなし。
4. メニュー Tools/ProtoLayout/Gimmick Generator Window を開き、Definition が `vrc-gimmicks.txt` になっていることを確認して Apply する。
   - 初回は UdonSharp スクリプト（Assets/ProtoLayout/Udon/ProtoToggleInteract.cs）の書き出しのみ、次回はプログラムアセット（ProtoToggleInteract.asset）の作成のみで終わる場合がある。各回のレポートの案内に従い、コンパイル完了後に再度 Apply すること（最大で Apply 3回）。
5. レポートに `g1: interact switch1 -> toggle-active lamp (ProtoToggleInteract, ManualSync, synced bool)` と `Gimmicks applied: 1` が出ること。
6. シーンで switch1 を選択し、Udon Behaviour（ProtoToggleInteract）が付いていて Target に lamp が入っていること。
7. ClientSim（再生）で switch1 をクリックするたびに lamp が表示／非表示に切り替わること。

同期の最終確認（アップロード後の実機、可能なら2人）は次段階とし、今回は手順7までが合格範囲。

---

# ギミック生成器 v1（語彙拡張）の検証手順

前提：Worlds SDK 3.10.6 入りのプロジェクトで、配置生成器一式が入っていること。仕様は docs/gimmick-v1-spec.md。

## 手順
1. GitHub の main から次の5ファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoGimmickGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-gimmick-room-v1.txt`（新規）
   - `Assets/ProtoLayout/Definitions/vrc-gimmicks-v1.txt`（新規）
   - docs 2件は任意（`docs/gimmick-v1-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 配置の生成：Layout Generator Window で `proto-gimmick-room-v1.txt` を選び Generate。レポートが期待値と一致すること。
   - 期待値：cube 8、Total 8、renderers 8、materials 3、外形 W 10.00 × H 1.30 × D 6.00、中心 (5.00, 0.65, 3.00)、Warnings なし
4. 回帰確認：Gimmick Generator Window で従来の `vrc-gimmicks.txt` を選び Apply し、g1 のレポート行が従来通り出て、ClientSim で lamp が切り替わること（v0 資産が壊れていないことの確認）。
5. v1 の Apply：Gimmick Generator Window の Definition を `vrc-gimmicks-v1.txt` に切り替えて Apply。初回は「STEP 1 DONE」（スクリプト3種の書き出し）、次に「STEP 2 DONE」（プログラムアセット作成）が出る場合がある。その都度コンパイル完了を待って Apply を押し直す。
6. レポートが期待値と一致すること（docs/gimmick-v1-spec.md §5 の4行＋「Gimmicks applied: 4」）。特に g3 行末の注記2つ（initial state baked: off／collider on src set to trigger）を確認する。
7. ヒエラルキーで btn1／zone1／pad1 をそれぞれ選択し、Udon Behaviour の Program Source が入っていること、フィールド（Target／Destination 等）が入っていること、選択時に Console エラーが出ないことを確認する。secret1 は Udon が付かず、非表示（inactive）になっていること。
8. ClientSim で確認する。
   - secret1 が最初から見えない
   - btn1 を押すと door1 が消え、もう一度押しても戻らない
   - zone1（statue1 のある区画）に入ると statue1 が現れ、出ると消える
   - pad1 を押すと dest1（右手前のマーカー）の位置へ移動する

## 合格範囲
手順8まで。同期の実機確認は保留中のため今回は含まない。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

---

# 配置 v2 拡張（mirror / arc / 回転拡張）の検証手順

仕様は docs/v1-spec.md §9〜§11。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-expand.txt`（新規）
   - docs は任意（`docs/v1-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致すること（cube 10／human 1／spawn 1、Total 12、renderers 14、materials 5、外形 W 10.20 × H 3.20 × D 6.20、中心 (5.00, 1.60, 3.00)、Warnings なし）。
4. `proto-expand.txt` を Generate し、レポートが期待値と一致すること。
   - 期待値：cube 13、Total 13、renderers 13、materials 3、外形 W 12.00 × H 3.10 × D 12.00、中心 (6.00, 1.55, 6.00)、Warnings なし
   - 内訳：床1＋柱2（mirror）＋ポスト5（元1＋arc 4）＋傾斜板1（rotZ=30）＋小板4（元1＋array 3、stepRotY で回転しながら上昇）
5. シーンビューで目視確認する。
   - 柱が x=6 を境に左右対称に立っている
   - ポスト4本が中心 (6,6)・半径 3.5 の円弧上にあり、中心を向いている
   - 傾斜板が Z 軸まわりに 30° 傾いている（下端が床すれすれ）
   - 小板4枚が右へ進みながら上がり、回転していく

## 合格範囲
手順5まで。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

---

# SDK 修飾キー（pickup / osync）の検証手順

前提：Worlds SDK 3.10.6 入りのプロジェクト。仕様は docs/v1-spec.md §12。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-pickup.txt`（新規）
   - docs は任意（`docs/v1-spec.md`、`README.md`、`docs/components-study.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致すること（SDK components 節が出ないことも含む）。
4. `proto-pickup.txt` を Generate し、レポートが期待値と一致すること。
   - 期待値：cube 4／sphere 1、Total 5、renderers 5、materials 3、外形 W 10.00 × H 1.20 × D 6.00、中心 (5.00, 0.60, 3.00)、Warnings なし
   - 続けて SDK components 節に次の3行が出ること
     - `ball: VRCPickup, VRCObjectSync, Rigidbody`
     - `cube1: VRCPickup, Rigidbody`
     - `pin: VRCPickup, VRCObjectSync, Rigidbody (kinematic)`
5. ヒエラルキーで ball／cube1／pin を選択し、Inspector に VRC_Pickup（pin と ball は VRC_ObjectSync も）と Rigidbody が付いていること、pin の Rigidbody が Is Kinematic 有効であることを確認する。ball に SphereCollider が付いていることも確認する（sphere は通常コライダーを外す生成のため、pickup 用に補われている）。
6. ClientSim で確認する。
   - ball を掴んで動かせる。離すと落ちる
   - cube1 も掴める
   - pin は掴めるが、離しても空中で落ちない（kinematic）

## 合格範囲
手順6まで。ObjectSync の複数人での同期確認は、保留中の同期確認と合わせて今回は含まない。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

---

# Station パターン（do=use-station）の検証手順

前提：Worlds SDK 3.10.6 入りのプロジェクト。仕様は docs/gimmick-v2-spec.md。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoGimmickGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-station-room.txt`（新規）
   - `Assets/ProtoLayout/Definitions/vrc-gimmicks-station.txt`（新規）
   - docs は任意（`docs/gimmick-v2-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 配置の生成：Layout Generator Window で `proto-station-room.txt` を選び Generate。レポートが期待値と一致すること。
   - 期待値：cube 4、Total 4、renderers 4、materials 3、外形 W 10.00 × H 1.10 × D 6.00、中心 (5.00, 0.55, 3.00)、Warnings なし
4. 回帰確認：Gimmick Generator Window で従来の `vrc-gimmicks.txt` を Apply し、g1 のレポート行と ClientSim の lamp 切替が従来通りであること。
5. Station の Apply：Definition を `vrc-gimmicks-station.txt` に切り替えて Apply。初回は「STEP 1 DONE」（ProtoStationInteract の書き出し）、次に「STEP 2 DONE」（プログラムアセット作成）が出る場合がある。その都度コンパイル完了を待って Apply を押し直す。
6. レポートが期待値と一致すること（`g6: interact chair1 -> use-station (ProtoStationInteract + VRCStation)` と「Gimmicks applied: 1」）。
7. ヒエラルキーで chair1 を選択し、VRC_Station コンポーネントが付いていること（Station Enter／Exit Player Location に chair1 自身が入っていること）、Udon Behaviour の Program Source が入り、Station フィールドにその VRC_Station が入っていることを確認する。選択時に Console エラーが出ないことも確認する。
8. ClientSim で chair1 をクリックし、座れることを確認する。移動またはジャンプで立てることも確認する。
   - 着座時の視点は椅子の向き（+Z 側）を向くのが正しい挙動。背もたれは向きの反対側（-Z 側）に置く。
   - 着座中は視点の水平回転が着座向き ±90° 程度に制限されるが、これは Station の標準挙動であり不具合ではない。

## 合格範囲
手順8まで。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

---

# text タイプ（TextMesh Pro）の検証手順

前提：TextMesh Pro のフォントアセットがあるプロジェクト（通常の Worlds SDK プロジェクトには LiberationSans SDF がある）。仕様は docs/v1-spec.md §13。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-text.txt`（新規）
   - docs は任意（`docs/v1-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致すること。
4. `proto-text.txt` を Generate し、レポートが期待値と一致すること。
   - 期待値：cube 2／text 2、Total 4、renderers 4、materials 3（floor／wall／TMP フォントマテリアル）、外形 W 10.00 × H 1.50 × D 6.00、中心 (5.00, 0.75, 3.00)、Warnings なし
5. シーンビューで目視確認する。
   - 奥の板（board）の手前の面に「ENTRANCE」の文字が見える（文字面は部屋側＝-Z を向いている）
   - 中央付近に「INFO」の文字が浮いている
6. ClientSim に入り、両方の文字が実機でも読めることを確認する。

## 合格範囲
手順6まで。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。特に materials の数がずれた場合は、その内訳（どのマテリアルが数えられたか）を切り分けるため、レポート全文を共有する。

---

# vmirror タイプ（VRC_MirrorReflection）の検証手順

前提：Worlds SDK 3.10.6 プロジェクト。仕様は docs/v1-spec.md §14。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-mirror.txt`（新規）
   - docs は任意（`docs/v1-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致すること。
4. `proto-mirror.txt` を Generate し、レポートが期待値と一致すること。
   - 期待値：cube 2／human 1／vmirror 1、Total 4、renderers 5、materials 4（floor／interact／human／鏡マテリアル）、外形 W 10.00 × H 2.10 × D 6.00、中心 (5.00, 1.05, 3.00)、Warnings なし
   - レポート末尾に「SDK components:」節があり、`mirror1: VRCMirrorReflection` の行があること
5. mirror1 を選択し、VRC_MirrorReflection コンポーネントが付いていること、オブジェクトのレイヤーが Water であることを確認する。
6. ClientSim に入り、鏡の周りを歩いて次を確認する。
   - 鏡のどちらの側から反射が見えるか（-Z 側＝person がいる側／+Z 側＝block がある側）
   - 反射に person や block、部屋が映っているか

## 合格範囲
手順6まで。鏡面の向きはこの検証で確定する（映る側が想定と逆だった場合は、サンプルの rotY と仕様書の記述を直す）。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

---

# Scene Descriptor 連携（spawn リンク）の検証手順

前提：Worlds SDK 3.10.6 プロジェクト。仕様は docs/v1-spec.md §15。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-spawns.txt`（新規）
   - docs は任意（`docs/v1-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致すること。
4. `proto-spawns.txt` を Generate し、レポートが期待値と一致すること。
   - 期待値：cube 1／spawn 2、Total 3、renderers 5、materials 2、外形 W 10.00 × H 0.10 × D 6.00、中心 (5.00, 0.05, 3.00)、Warnings なし
5. 生成器ウィンドウの「Link Spawns to Scene Descriptor」ボタンを押し、レポートが次と一致すること。
   - `Scene Descriptor found on '<オブジェクト名>'.`（シーンに既存の Descriptor がある場合）または `Scene Descriptor created on 'ProtoSceneDescriptor'.`
   - `Linked 2 spawn(s): s1, s2`
   - `Read-back Spawns count: 2`
6. レポートに名前が出たオブジェクトを選択し、VRC_SceneDescriptor の Spawns 配列が [s1, s2] の順で参照されていることを確認する。あわせて、VRC_PipelineManager が自動で付いたかどうかも確認する（付く想定だが、付かない場合はその旨を報告する）。
7. もう一度 Link ボタンを押し、同じレポートになること（Descriptor が増えていないこと）を確認する。
8. ClientSim に入り、プレイヤーが s1 の位置（x=2, z=3）に、+X 方向（部屋の中央側）を向いて出現することを確認する。

## 合格範囲
手順8まで。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

---

# csend 修飾キー（VRC Contact Sender）の検証手順

前提：Worlds SDK 3.10.6 プロジェクト。仕様は docs/v1-spec.md §16。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-contact.txt`（新規）
   - docs は任意（`docs/v1-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致すること。
4. `proto-contact.txt` を Generate し、レポートが期待値と一致すること。
   - 期待値：cube 2／cyl 1、Total 3、renderers 3、materials 3、外形 W 10.00 × H 1.70 × D 6.00、中心 (5.00, 0.85, 3.00)、Warnings なし
   - レポート末尾の「SDK components:」節に次の2行があること（コンポーネントからの読み戻し値）
     - `zone1: VRCContactSender (tags=ProtoPush, shape=Sphere, radius=0.80)`
     - `pole1: VRCContactSender (tags=ProtoPole, shape=Capsule, radius=0.30)`
5. zone1 と pole1 を選択し、VRC Contact Sender コンポーネントの Collision Tags と Shape がレポートの読み戻し値と一致することを Inspector で確認する。

## 合格範囲
手順5まで。実機での Receiver との接触判定は、Receiver を持つアバター側の検証（身体図式キャリブレーション側の検証系）に属するため、ここでは対象外とする。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

---

# pedestal タイプ（VRC_AvatarPedestal）の検証手順

前提：Worlds SDK 3.10.6 プロジェクト。仕様は docs/v1-spec.md §17。

## 手順
1. GitHub の main から次のファイルを取得し、プロジェクトの同じ相対パスへ配置する。
   - `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）
   - `Assets/ProtoLayout/Definitions/proto-pedestal.txt`（新規）
   - docs は任意（`docs/v1-spec.md`、`README.md`）
2. Unity のコンパイルが終わるまで待つ。エラーが出たら、エラー全文を共有する。
3. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致すること。
4. `proto-pedestal.txt` を Generate し、レポートが期待値と一致すること。
   - 期待値：cube 1／pedestal 1、Total 2、renderers 2、materials 2、外形 W 10.00 × H 0.22 × D 6.00、中心 (5.00, 0.11, 3.00)、Warnings なし
   - レポート末尾の「SDK components:」節に次の行があること（コンポーネントからの読み戻し値）
     - `ped1: VRCAvatarPedestal (blueprintId=avtr_00000000-0000-0000-0000-000000000000, placement=ped1_place)`
5. ped1 を選択し、VRC_AvatarPedestal の Blueprint Id と Placement（ped1_place）がレポートの読み戻し値と一致し、Change Avatar On Use が有効なことを Inspector で確認する。子に ped1_base（台座）と ped1_place があることも確認する。

## 合格範囲
手順5まで。サンプルのブループリント ID はダミーのため、ClientSim でアバターは表示されない。実在する公開アバターの ID に差し替えた場合の表示確認は任意（差し替えて表示された場合は、その旨を報告する）。インタラクトで着替える動作は Udon が別途必要なため対象外。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

## Play モードで表示を確認する場合の注意
ClientSim（Play モード）は、Scene Descriptor の Spawns に有効なスポーンが1つも無いと開始できない（"Trying to get a Spawn Point but the Scene Descriptor doesn't have one" で停止する）。pedestal 単体の定義には spawn が含まれないため、表示確認には spawn を含む定義（例：`proto-pedestal-play.txt`）を使い、Generate の後に「Link Spawns to Scene Descriptor」を押し直してから Play すること。別の定義を Generate すると前回の生成物は消えるため、そのたびに Link の押し直しが必要（仕様 §15 の通り）。


# prefab の col= 対応の検証手順

prefab 行で col=off が効くようになったことの確認（従来は生成時に無視されていた）。

## 前提
Worlds SDK 入りの検証用プロジェクト。生成器ウィンドウが開けること。

## 準備：Collider を持つプレハブを1つ用意する
1. Hierarchy で右クリック > 3D Object > Cube で Cube を作る
2. その Cube を Project ウィンドウの Assets 直下へドラッグしてプレハブ化する（名前は任意。例：ColTest.prefab）
3. シーン側の Cube は削除してよい。プレハブのパス（例：`Assets/ColTest.prefab`）を控える

## 手順
1. GitHub の main から `Assets/ProtoLayout/Editor/ProtoLayoutGenerator.cs`（差し替え）と `Assets/ProtoLayout/Definitions/proto-prefab-col.txt`（新規）を取得し、プロジェクトの同じ場所へ置く。コンパイルが終わるまで待つ。エラーが出た場合は、その全文を共有する
2. 回帰確認：`proto-room.txt` を Generate し、レポートが従来の期待値と完全一致することを確認する
3. `proto-prefab-col.txt` を開き、2行の `path=Assets/ReplaceMe.prefab` を、手順「準備」で控えたプレハブのパスに書き換える（2行とも同じパスにする）
4. `proto-prefab-col.txt` を Generate する（レポートの件数は選んだプレハブに依存するため、数値の照合はしない。Warnings はプレハブのピボット注意が2件出るのが正常）
5. Hierarchy で p1 を選び、Inspector を確認する：元プレハブと同じ Collider（例：Box Collider）が付いていること
6. Hierarchy で p2 を選び、子オブジェクトまで含めて確認する：**Collider が1つも無い**こと（p2 自身と、その子全て）

## 合格範囲
手順5・6。p2 に Collider が残っている場合は、残っていたオブジェクト名を共有する。不具合時は、期待値と実測値の対比（レポート全文）と、エラーがある場合はログ本文を共有する。

# ProtoLayout v0 — 検証手順書

AIと共同でVRChatワールドの初期プロトタイピングを行うための、仮アセット配置ツール（試作v0）。
定義ファイル（平文テキスト）を書くと、Cube等のプリミティブやPrefabがシーンに配置される。
設計書：`workspace/research_notes/vrchat-world-scenery-placement-20261128-0743/prototype-design.md`

## 受け渡し方式（決定事項）

- 定義ファイルは**対象のUnityプロジェクト内**（`Assets/ProtoLayout/Definitions/`）に置き、受け渡しはチャット経由で固定ファイル名とする。Muse側でもワークスペースにミラー保管する。
- 理由：生成器のエラーは「ファイル名＋行番号」で出るため、プロジェクト内の実ファイルとMuse側の写しが常に一致していることがデバッグの前提になる。リポジトリ管理への移行は継続プロジェクト化した時点で行う。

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
- 種別：cube / cyl / sphere / prefab / array / human / spawn / note。詳細は設計書 §3。
- マテリアルは役割名で指定する：floor（濃い灰）/ wall（明るい灰）/ prop（茶）/ interact（オレンジ）/ trigger（半透明の赤）/ human（青）/ spawn（緑）。
- 検証エラーが1件でもあると、シーンは変更されず、エラーが全件表示される。

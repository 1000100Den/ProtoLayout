# ProBuilder API 調査（2026-11-28、公式ドキュメントで確認）

対象：Unity 2022.3.22f1 に付属する ProBuilder 5.x 系。

## 確認した一次情報
- ShapeGenerator クラス（UnityEngine.ProBuilder 名前空間、Assembly: Unity.ProBuilder）
  https://docs.unity3d.com/Packages/com.unity.probuilder@5.1/api/UnityEngine.ProBuilder.ShapeGenerator.html
- ProBuilder Scripting API 概要（ToMesh / Refresh の使い方の公式例）
  https://docs.unity3d.com/Packages/com.unity.probuilder@5.2/manual/api.html

## 確認できたシグネチャ
- `GenerateStair(PivotLocation pivotType, Vector3 size, int steps, bool buildSides)` → ProBuilderMesh
  - size は階段全体のバウンディングボックス。buildSides=false だと踏面と蹴込みのみで側面・背面を作らない。
- `GenerateDoor(PivotLocation pivotType, float totalWidth, float totalHeight, float ledgeHeight, float legWidth, float depth)` → ProBuilderMesh
  - ledgeHeight はドア枠上端からオブジェクト上端までの高さ、legWidth は両側の脚の幅。
- どちらも「新しい GameObject に付いた ProBuilderMesh コンポーネント」を返す。
- PivotLocation は Center / FirstCorner の2値。
- 生成・変更後は `ProBuilderMesh.ToMesh()`（Unity Mesh へ反映）と `Refresh()`（UV・法線・接線・コリジョン再計算）を呼ぶのが公式例の手順。
- 同じシグネチャは 4.3 / 5.0 / 5.1 / 6.0 の各版ドキュメントで同一であることを確認（版差異のリスクは小さい）。

## 設計判断
1. **依存方式はリフレクション**：生成器本体は ProBuilder を直接参照しない。
   - 理由：直接参照すると、ProBuilder 未導入プロジェクトでは生成器全体がコンパイルエラーになり、従来の「SDK・パッケージ非依存で動く」性質が失われる。
   - リフレクションなら、未導入時は stairs / door 行だけが検証エラー（行番号付き）になり、他の種別は従来通り動く。
   - 型は Assembly 名指定で探し、失敗したら読み込み済みアセンブリを走査するフォールバック付き。
2. **ピボット差異は実測バウンスで吸収**：生成後に Renderer.bounds を測り、「足元中心（bounds の XZ 中心・Y 最小）」が定義の at と一致するよう位置を補正する。PivotLocation の解釈や形状ごとの原点差異に依存しない。
3. 対象形状は当面 stairs / door の2種（候補名「ドア・階段」に対応）。arch 等は必要になったら追加する。

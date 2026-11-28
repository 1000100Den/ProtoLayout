# ギミック最小試作：アップロード後の実機・同期確認手順

対象：proto-gimmick-room.txt ＋ vrc-gimmicks.txt（g1: switch1 → lamp）で構築したシーン。
ClientSim までの確認は完了済み。ここでは「実クライアントで動き、同期が成立すること」を確認する。

## 0. アップロード前の確認（Unity）
- シーンに配置ルート `__Proto_proto-gimmick-room` があり、switch1 に Udon Behaviour（ProtoToggleInteract）が付いていて、Program Source と Target（lamp）が入っていること。
- プロジェクト内に `Assets/ProtoLayout/Udon/ProtoToggleInteract.cs` と `ProtoToggleInteract.asset` の両方があること（片方でも欠けると実機で動かない）。
- Console にエラーがないこと。
- シーンを保存すること。

## 1. Build & Test（実クライアントでの単独確認）
1. VRChat SDK の Control Panel を開き、Builder タブで「Build & Test」を実行する。
2. 起動した VRChat クライアントでワールドに入る。
3. 確認1：入った直後、lamp が見えている（初期状態 ON）。
4. 確認2：switch1 に照準を合わせると Interact の表示が出て、操作すると lamp が消える。再度操作すると lamp が戻る。
- ここで動かなければ、アップロード以前の問題。VRChat の output_log（該当部分）と Unity Console の内容を共有する。

## 2. アップロード
1. Control Panel の Builder タブで「Build & Publish for Windows」を実行する。
2. ワールド名は検証用と分かる名前（例：ProtoLayout Gimmick Test）にし、公開範囲は Private（非公開）にする。
3. アップロードが完了したら、そのワールドに入る。

## 3. 同期確認（本命）
- 確認3（2人・同一インスタンス）：相手がいる状態で自分が switch1 を操作し、数秒以内に相手側でも lamp の表示が切り替わること。逆方向（相手が操作 → 自分側で切り替わる）も確認する。
- 確認4（遅延入室）：lamp を消した状態にしておき、その状態のインスタンスへ後から入った人に、最初から lamp が消えて見えること。
  - 確認4は「もう1人の参加者」か「別アカウントでの参加」が必要。一人では同一インスタンスへの遅延入室を再現できないため、実施できない場合は未確認として残し、確認3までで一旦締めてよい（その旨を報告する）。

## 4. 報告形式
- 確認1〜4のそれぞれについて、成立／不成立／未実施を報告する。
- 不成立があった場合は、状況（誰の画面で・何がどう見えたか）に加えて、VRChat の output_log の該当部分（Udon / Networking 周辺のエラー行）を共有する。Console のスクリーンショットではなくログ本文で。

## 5. 不成立時の切り分けメモ（先に読まなくてよい）
- 確認2が不成立：Interact が届いていないか、Udon が実機でコンパイルできていない。output_log の Udon コンパイルエラー有無が第一の切り分け。
- 確認3が不成立：同期経路の問題。所有権（Interact 時に SetOwner でクリックした人へ移す設計）が効いているか、output_log のシリアライズ関連の警告を見る。
- 確認4だけ不成立：遅延入室時の初期値配送の問題。ManualSync の同期変数は最新値が新規入室者に届く前提で設計しているため、再現した場合は生成コード側の見直し対象になる。

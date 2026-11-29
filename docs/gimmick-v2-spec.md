# ギミック生成器 v2 仕様（Station パターン）

コンポーネント対応検討（docs/components-study.md）第1群の第2弾。Station は「タイプ」ではなくギミックのパターンとして実装した。理由：VRC_Station はコンポーネント単体では動作せず、座席処理を行う Udon プログラムが必須であり、その生成基盤（プログラムアセット作成を含む）はギミック生成器側にあるため。

## パターン

`gimmick <id> on=interact src=<椅子オブジェクト> do=use-station [mobility=mobile|immobilize|vehicle]`

- target は取らない（Station は src 自身に付く）。
- 生成物：src に VRCStation コンポーネント（VRC.SDK3.Components.VRCStation、リフレクションで付与）＋ UdonSharp スクリプト ProtoStationInteract。
- VRCStation の stationEnterPlayerLocation／stationExitPlayerLocation には src 自身の Transform を設定する（公式ドキュメントの「entry and exit point set to itself」に従う）。つまり座る位置は src の足元中心（at= の位置）になる。座面の高さに合わせたい場合は、src のオブジェクト自体を座面の高さに置く（サンプルの chair1 は座面プレート）。
- mobility は任意。未指定ならコンポーネントの既定値。指定時は PlayerMobility 列挙（Mobile／Immobilize／ImmobilizeForVehicle）へ反映する。
- ProtoStationInteract の動作：Interact でローカルプレイヤーを UseStation、着座中にもう一度 Interact すると ExitStation。OnStationEntered／Exited（ローカルプレイヤーのみ）で着座状態を追跡する。通常の離脱（移動／ジャンプ）もコンポーネント既定で可能。
- 同期変数は持たない。Station の占有状態の同期は VRChat 本体が行う。
- Collider は src の既存のもの（配置で生成されたもの）を Interact 範囲として使う。公式ドキュメントによれば、Collider が無い場合は VRChat／ClientSim が読み込み時に trigger の BoxCollider を自動で足す。

## 検証サンプル

配置 `proto-station-room.txt`：cube 4、Total 4、renderers 4、materials 3、外形 W 10.00 × H 1.10 × D 6.00、中心 (5.00, 0.55, 3.00)、Warnings なし。
ギミック `vrc-gimmicks-station.txt` の期待レポート：`g6: interact chair1 -> use-station (ProtoStationInteract + VRCStation)` と `Gimmicks applied: 1`。
ClientSim 確認：chair1 をクリックすると座り、移動／ジャンプで立てること。

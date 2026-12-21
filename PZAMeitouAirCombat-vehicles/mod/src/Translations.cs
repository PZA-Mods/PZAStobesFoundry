// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.6.1: the player-facing texts of the guns (menu rows, window, notices) in Russian, Chinese and Japanese, keyed by the English text
// ({1}, {2} places). Meitou keeps only the game's own language (ModContext.AddTranslations). The long help page is the same keys, line by line.
namespace PZA.AirCombat.Meitou;

public static class Translations
{
    /// <summary>English, Russian, Chinese, Japanese.</summary>
    public static readonly string[][] Table =
    [
        ["Man this gun as a job", "Поставить расчётом (задание)", "指派为火炮岗位", "この砲を持ち場にする"],
        ["Man (job)", "Назначить", "指派岗位", "持ち場に"],
        ["Pick up the gun", "Поднять орудие", "搬起火炮", "砲を持ち上げる"],
        ["Pick up", "Поднять", "搬起", "持つ"],
        ["Set down", "Поставить", "放下", "置く"],
        ["Set the carried gun down here", "Поставить орудие здесь", "把火炮放在这里", "砲をここに置く"],
        ["Job given: man {1} {2}.", "Задание: расчёт орудия {1} {2}.", "已指派岗位：操作 {1} {2}。", "持ち場を指定：{1} {2}。"],
        ["Cannot give the job: the gun or the character is gone.", "Нельзя дать задание: нет орудия или персонажа.", "无法指派：火炮或角色不存在。", "持ち場を指定できない：砲かキャラクターがいない。"],
        ["The gun is being carried: set it down first.", "Орудие несут: сначала поставьте его.", "火炮正在被搬运：请先放下。", "砲は運搬中：先に置くこと。"],
        [CrewRules.AlreadyCarrying, "Этот персонаж уже несёт орудие.", "该角色已经在搬运一门火炮。", "このキャラクターはすでに砲を運んでいる。"],
        [CrewRules.GunManned, "За этим орудием уже кто-то стоит.", "已有别人在操作这门火炮。", "この砲には別の者がついている。"],
        [CrewRules.GunCarried, "Это орудие уже несёт кто-то другой.", "别人正在搬运这门火炮。", "この砲は別の者が運んでいる。"],
        [CrewRules.CarrierDown, "Этот персонаж без сознания.", "该角色已倒下。", "そのキャラクターは倒れている。"],
        ["{1} {2} picked up. Right-click the ground to set it down.", "{1} {2}: поднято. Правый клик по земле, чтобы поставить.", "已搬起 {1} {2}。右键点击地面放下。", "{1} {2} を持ち上げた。地面を右クリックで置く。"],
        ["{1} {2} set down.", "{1} {2}: поставлено.", "{1} {2} 已放下。", "{1} {2} を置いた。"],
        ["{1} {2} was dropped.", "{1} {2}: брошено на землю.", "{1} {2} 掉在了地上。", "{1} {2} は地面に落ちた。"],
        ["Could not reach the gun.", "Не удалось добраться до орудия.", "无法到达火炮处。", "砲まで行けなかった。"],
        ["Nobody is carrying a gun.", "Никто не несёт орудие.", "没有人在搬运火炮。", "誰も砲を運んでいない。"],
        ["Select the character who should carry the gun first.", "Сначала выберите персонажа, который понесёт орудие.", "请先选择要搬运火炮的角色。", "先に砲を運ぶキャラクターを選ぶこと。"],
        ["being carried", "несут", "搬运中", "運搬中"],
        ["on the job", "на задании", "在岗", "任務中"],
        ["flak mount", "зенитка", "高射炮", "高射砲"],
        ["field gun", "полевая пушка", "野战炮", "野砲"],
        ["howitzer", "гаубица", "榴弹炮", "榴弾砲"],
        ["catapult", "катапульта", "投石机", "投石機"],
        ["rocket launcher", "ракетная установка", "火箭发射架", "ロケット発射機"],
        ["Place a flak gun here", "Поставить зенитку здесь", "在此放置高射炮", "ここに高射砲を置く"],
        ["Place a field gun here", "Поставить полевую пушку здесь", "在此放置野战炮", "ここに野砲を置く"],
        ["Place a howitzer here", "Поставить гаубицу здесь", "在此放置榴弹炮", "ここに榴弾砲を置く"],
        ["Place a catapult here", "Поставить катапульту здесь", "在此放置投石机", "ここに投石機を置く"],
        ["Place a rocket launcher here", "Поставить ракетную установку здесь", "在此放置火箭发射架", "ここにロケット発射機を置く"],
        ["Man the gun", "Встать к орудию", "操作火炮", "砲につく"],
        ["Leave the gun", "Оставить орудие", "离开火炮", "砲を離れる"],
        ["Take the gun down", "Разобрать орудие", "拆除火炮", "砲を撤去"],
        ["Choose a spot to shell", "Выбрать место обстрела", "选择炮击地点", "砲撃地点を選ぶ"],
        ["Cease fire at the spot", "Прекратить огонь", "停止炮击", "砲撃をやめる"],
        ["Leave", "Уйти", "离开", "離れる"],
        ["Take down", "Разобрать", "拆除", "撤去"],
        ["Choose spot", "Цель", "选地点", "地点指定"],
        [PlayerSay.NoGunner, "у орудия никого нет: оно не будет стрелять, пока кто-нибудь не встанет к нему (правый клик, Встать к орудию)", "无人操作此炮：有人操作之前不会开火（右键点击火炮，操作火炮）", "この砲には誰もついていない：誰かがつくまで撃たない（砲を右クリックして「砲につく」）"],
        [PlayerSay.TooNear, "{1} м ближе минимальной дальности орудия ({2} м): оно не выстрелит", "{1} 米小于此炮最小射程（{2} 米）：不会开火", "{1} m はこの砲の最短射程（{2} m）より近い：撃たない"],
        [PlayerSay.TooFar, "{1} м дальше дальности орудия ({2} м): оно не выстрелит", "{1} 米超出此炮射程（{2} 米）：不会开火", "{1} m はこの砲の射程（{2} m）の外：撃たない"],
        [PlayerSay.Restocking, "ракеты кончились: расчёт перезаряжает, ещё {1} с", "火箭用尽：炮组正在装填，还需 {1} 秒", "ロケット切れ：装填中、あと {1} 秒"],
        ["{1}: {2}% off, {3}% left", "{1}: -{2}%, осталось {3}%", "{1}：损失 {2}%，剩余 {3}%", "{1}：{2}% 損傷、残り {3}%"],
        ["No Scrap Rounds left.","Не осталось самодельных патронов.", "没有废料弹了。", "スクラップ弾が尽きた。"],
        ["That gun is gone.","Этого орудия больше нет.", "该火炮已不存在。", "その砲はもうない。"],
        ["{1} {2} taken down.", "{1} {2}: разобрано.", "{1} {2} 已拆除。", "{1} {2} を撤去した。"],
        ["Too many guns placed already.", "Уже слишком много орудий.", "放置的火炮已达上限。", "砲が多すぎる。"],
        ["No ground there to place a gun.", "Здесь нет земли для орудия.", "那里没有可放置火炮的地面。", "そこには砲を置ける地面がない。"],
        ["{1} {2} placed. Right-click it to man it.", "{1} {2}: установлено. Правый клик, чтобы встать к нему.", "{1} {2} 已放置。右键点击以操作。", "{1} {2} を設置。右クリックで操作につく。"],
        ["Cannot man the gun: it or the gunner is gone, or the gunner is down.", "Нельзя встать к орудию: его или стрелка нет, либо стрелок без сознания.", "无法操作火炮：火炮或炮手不存在，或炮手已倒下。", "砲につけない：砲か射手がいないか、射手が倒れている。"],
        ["Select the character who should man the gun first.", "Сначала выберите персонажа, который встанет к орудию.", "请先选择要操作火炮的角色。", "先に砲につくキャラクターを選ぶこと。"],
        ["PZA'S AIR COMBAT: GUNS", "PZA: ОРУДИЯ", "PZA 空战：火炮", "PZA 対空戦：砲"],
        ["{1} {2}  |  crew: {3}  |  {4}  |  {5}-{6} m  |  {7}", "{1} {2}  |  расчёт: {3}  |  {4}  |  {5}-{6} м  |  {7}", "{1} {2}  |  炮手：{3}  |  {4}  |  {5}-{6} 米  |  {7}", "{1} {2}  |  射手：{3}  |  {4}  |  {5}-{6} m  |  {7}"],
        ["yes", "есть", "有", "あり"],
        ["NONE", "НЕТ", "无", "なし"],
        ["ready", "готово", "就绪", "準備完了"],
        ["reload {1} s", "заряжание {1} с", "装填 {1} 秒", "装填 {1} 秒"],
        ["rockets {1}/{2}", "ракеты {1}/{2}", "火箭 {1}/{2}", "ロケット {1}/{2}"],
        ["restocking {1} s", "перезарядка {1} с", "补充中 {1} 秒", "補充中 {1} 秒"],
        ["shelling a spot {1} m off", "обстрел точки в {1} м", "正在炮击 {1} 米外的地点", "{1} m 先の地点を砲撃中"],
        ["watching the sky", "следит за небом", "监视天空", "上空を監視中"],
        ["no spot chosen", "цель не выбрана", "未选择地点", "地点未指定"],
        ["No guns yet: right-click the ground with a character selected and place one.", "Орудий пока нет: выберите персонажа, щёлкните правой кнопкой по земле и поставьте орудие.", "还没有火炮：选中角色后右键点击地面即可放置。", "砲がまだない：キャラクターを選んで地面を右クリックして設置する。"],
        ["The first selected character gets the job: they come back to the gun until you press Leave.", "Первый выбранный персонаж получает задание и возвращается к орудию, пока вы не нажмёте «Уйти».", "第一个选中的角色获得此岗位：在你按“离开”之前会一直回到火炮旁。", "最初に選んだキャラクターの持ち場になる：「離れる」を押すまで砲に戻る。"],
        ["Click the ground to shell it. An empty gun is manned first.", "Щёлкните по земле для обстрела. К пустому орудию сначала встанет персонаж.", "点击地面进行炮击。无人火炮会先派人操作。", "地面をクリックして砲撃。無人の砲にはまず射手がつく。"],
        [Help1, "Установка: выберите персонажа, щёлкните правой кнопкой по земле и выберите орудие. Оно смотрит от персонажа.", "放置：选中角色，右键点击地面并选择火炮。炮口背向该角色。", "設置：キャラクターを選び、地面を右クリックして砲を選ぶ。砲はキャラクターの反対を向く。"],
        [Help2, "Расчёт: правый клик по орудию, Встать к орудию, или кнопка в этом окне. Орудие без расчёта не стреляет.", "操作：右键点击火炮选择操作火炮，或按本窗口的按钮。无人的火炮不会开火。", "操作：砲を右クリックして「砲につく」、またはこの窓のボタン。無人の砲は撃たない。"],
        [Help3, "Зенитка сама бьёт по летающим. Полевую пушку, гаубицу, катапульту и ракетную установку наведите кнопкой выбора цели и щёлкните по земле. Красный текст: вне дальности.", "高射炮自动射击飞行目标。野战炮、榴弹炮、投石机和火箭发射架：按选地点后点击地面。红字表示超出射程。", "高射砲は飛行目標を自動で撃つ。野砲、榴弾砲、投石機、ロケット発射機は地点指定を押して地面をクリック。赤字は射程外。"],
        [Help4, "Ракетная установка держит 6 ракет, потом расчёт перезаряжает 20 с. Без указанной точки она сама бьёт по летающим управляемой ракетой, затем по врагам на земле.", "火箭发射架装 6 枚火箭，打完后装填 20 秒。未指定地点时，它先用制导火箭打飞行目标，再打地面敌人。", "ロケット発射機は6発。撃ち切ると20秒で補充。地点指定がなければ、まず飛行目標を誘導弾で、次に地上の敵を撃つ。"],
        [Help6, "Задание: Shift или пункт «Поставить расчётом» добавляет его в список заданий; персонаж возвращается к орудию после нокаута или вашего приказа. «Уйти», удаление задания или разбор орудия отменяют его.", "岗位：按住 Shift 或选“指派为火炮岗位”会加入任务列表；角色在昏迷或执行你的命令后会回到火炮。按“离开”、删除任务或拆除火炮即取消。", "持ち場：Shiftか「この砲を持ち場にする」で仕事リストに入る。気絶や命令の後は砲に戻る。「離れる」、仕事の削除、砲の撤去で解除。"],
        [Help7, "Переноска: «Поднять орудие», затем правый клик по земле. Несущий бежит медленнее и не стреляет; при нокауте орудие остаётся на земле. После загрузки сохранения орудие стоит там, где был носильщик.", "搬运：先“搬起火炮”，再右键点击地面放下。搬运者跑得更慢且无法开火；倒下时火炮落在地上。读档后火炮位于搬运者存档时的位置。", "運搬：「砲を持ち上げる」の後、地面を右クリック。運ぶ者は足が遅く撃てない。倒れると砲は地面に残る。ロード後、砲は運んでいた場所に置かれる。"],
        [Help8, "Ручной огонь: спаренная зенитка стреляет каждые 0,3 с и помогает целиться, когда вы близко к упреждению. Расчёт по заданию стреляет сам, пока не выстрелите вы, и снова берёт орудие через 5 с после вашего последнего выстрела.", "手动射击：双管高射炮每 0.3 秒开火一次，当你接近提前量时会辅助瞄准。岗位炮手会自动射击，直到你开火；你最后一发 5 秒后他重新接手。", "手動射撃：連装高射砲は0.3秒ごとに撃ち、見越し点に近いと照準を補助する。持ち場の砲手はあなたが撃つまで自動で撃ち、最後の射撃から5秒で再び引き継ぐ。"],
        ["Launch a drone to circle here", "Запустить дрон кружить здесь", "发射无人机在此盘旋", "ドローンを発進させここを旋回させる"],
        ["Drone: circle here instead", "Дрон: кружить здесь", "无人机：改为在此盘旋", "ドローン：ここを旋回する"],
        ["Drone: open the CRT feed", "Дрон: открыть видеоканал", "无人机：打开CRT画面", "ドローン：CRT映像を開く"],
        ["Not available in multiplayer (joined game)", "Недоступно в мультиплеере (вы подключились к игре)", "多人游戏中不可用（已加入游戏）", "マルチプレイでは使えない（参加中のゲーム）"],
        ["LASER: keep the crosshair on the target until it hits   |   left click: fire   right click: next mode   wheel: zoom   Esc: leave\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "ЛАЗЕР: держите прицел на цели до попадания   |   левый клик: огонь   правый клик: следующий режим   колесо: зум   Esc: выйти\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "激光：保持准星对准目标直到命中   |   左键：发射   右键：切换模式   滚轮：缩放   Esc：退出\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "レーザー：命中まで照準を目標に合わせ続ける   |   左クリック：発射   右クリック：次のモード   ホイール：ズーム   Esc：終了\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall"],
        ["LOCK-ON: fire and forget at whoever stands under the crosshair   |   left click: fire   right click: next mode   wheel: zoom   Esc: leave\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "ЗАХВАТ: выстрелил и забыл, по тому, кто стоит под прицелом   |   левый клик: огонь   правый клик: следующий режим   колесо: зум   Esc: выйти\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "锁定：对准星下的目标发射后不管   |   左键：发射   右键：切换模式   滚轮：缩放   Esc：退出\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "ロックオン：照準の下にいる者へ撃ちっぱなし   |   左クリック：発射   右クリック：次のモード   ホイール：ズーム   Esc：終了\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall"],
        ["STEER: fire, then fly the missile in with the mouse   |   left click: fire   right click: next mode   wheel: zoom   Esc: leave\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "РУЧНОЕ: выстрелите и ведите ракету мышью   |   левый клик: огонь   правый клик: следующий режим   колесо: зум   Esc: выйти\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "手动：发射后用鼠标引导导弹   |   左键：发射   右键：切换模式   滚轮：缩放   Esc：退出\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall", "手動誘導：発射してマウスでミサイルを操る   |   左クリック：発射   右クリック：次のモード   ホイール：ズーム   Esc：終了\nNarkOS: drone launch | drone feed | drone mode laser|lock|steer | drone fire | drone recall"],
        ["Launch a gas missile at this spot", "Запустить газовую ракету сюда", "向此处发射毒气导弹", "ここに毒ガスミサイルを撃つ"],
        [Help15, "Газовая ракета: из шахты правый клик по месту, «Запустить газовую ракету сюда». Слабый взрыв и жёлто-зелёное ядовитое облако примерно на две с половиной минуты, расходится с 30 до 70 м и редеет. Все внутри получают отравление газом, как в игре: броня с защитой от газа его снижает, а у рыболюдей, роботов и скелетов иммунитет.", "毒气导弹：从发射井右键点击地点，选择“向此处发射毒气导弹”。它小规模爆炸，留下约两分半钟的黄绿色毒云，从30米扩散到70米并逐渐变稀。里面的人会受到游戏本身的毒气伤害：有防毒能力的护甲可以减轻，鱼人、机器人和骷髅免疫。", "毒ガスミサイル：サイロから地点を右クリックし「ここに毒ガスミサイルを撃つ」。小さく炸裂し、黄緑色の毒雲が約2分半残り、30 mから70 mへ広がって薄れる。中にいる者はゲーム本来の毒ガスを受ける：ガス防護のある防具で軽減でき、フィッシュマン、ロボット、スケルトンは無効。"],
        [Help14, "Барражирующий дрон: выберите персонажа, правый клик по земле: «Запустить дрон кружить здесь». Он поднимается примерно на 110 м и восемь минут кружит над местом с четырьмя управляемыми ракетами; вражеские зенитки могут его сбить, а без топлива он летит домой. Снова правый клик по земле: «Дрон: открыть видеоканал» (или консоль «air drone feed», или «drone feed» в терминале NarkOS). В канале мышь поворачивает камеру, колесо — зум, левый клик — огонь, правый клик меняет наведение: ЛАЗЕР (ракета идёт на прицел: держите его на цели), ЗАХВАТ (выстрелил и забыл, по тому, кто под прицелом) или РУЧНОЕ (вид едет на ракете, мышь ведёт её). Esc, клавиша ходьбы или B на геймпаде закрывают канал. Нужен PZA's Director's Kit.", "巡飞无人机：选中一个角色，右键点击地面：“发射无人机在此盘旋”。它爬升到约110米，带着四枚制导导弹在该地点上空盘旋八分钟；敌方高射炮可以把它击落，燃料耗尽时它会飞回。再次右键点击地面：“无人机：打开CRT画面”（或控制台“air drone feed”，或NarkOS终端的“drone feed”）。画面中鼠标转动镜头，滚轮缩放，左键发射，右键切换制导：激光（导弹追踪准星：保持准星在目标上）、锁定（对准星下的目标发射后不管）或手动（视角跟随导弹，用鼠标引导）。Esc、行走键或手柄B键退出画面。需要 PZA's Director's Kit。", "徘徊型ドローン：キャラクターを選び、地面を右クリック：「ドローンを発進させここを旋回させる」。約110 mまで上昇し、誘導ミサイル4発を積んで8分間その地点を旋回する。敵の高射砲に撃墜されることがあり、燃料が尽きると帰還する。もう一度地面を右クリック：「ドローン：CRT映像を開く」（またはコンソール「air drone feed」、NarkOS端末の「drone feed」）。映像ではマウスでカメラを回し、ホイールでズーム、左クリックで発射、右クリックで誘導を切り替える：レーザー（ミサイルは照準を追う：目標に当て続ける）、ロックオン（照準の下にいる者へ撃ちっぱなし）、手動誘導（視点がミサイルに乗り、マウスで操る）。Esc、歩行キー、パッドのBで映像を閉じる。PZA's Director's Kit が必要。"],
        [Help16, "Сценарии (для записи видео; работают со скрытым интерфейсом, F7, и не во время набора текста): Shift + = (или Shift + Numpad+) запускает behemoth_cue.txt, Shift + - (или Shift + Numpad-) — vest_cue.txt, оба в папке мода. Каждое нажатие выполняет следующий шаг. Сценарий жилета действует за управляемого персонажа: 1-е нажатие ставит СВУ по команде у его ног, 2-е подрывает его, 3-е подрывает надетый тактический жилет со взрывчаткой (как ЖИЛЕТ СВУ > Взорвать). Измените и сохраните файл, чтобы поменять или повторить шаги; законченный сценарий до этого не запускается снова.", "提示表（用于录制；隐藏界面 F7 时也能用，打字时无效）：Shift + =（或 Shift + 小键盘+）运行 behemoth_cue.txt，Shift + -（或 Shift + 小键盘-）运行 vest_cue.txt，两者都在模组文件夹中。每按一次执行下一步。背心流程作用于你操控的角色：第1次在其脚下放置遥控IED，第2次引爆它，第3次引爆其穿着的战术IED背心（同 IED背心 > 引爆）。编辑并保存文件即可修改或重新运行；已完成的流程在此之前不会再次开始。", "キューシート（録画用。HUDを隠しても（F7）使え、文字入力中は無効）：Shift + =（またはShift + テンキー+）でbehemoth_cue.txt、Shift + -（またはShift + テンキー-）でvest_cue.txtを実行。どちらもModフォルダにある。押すたびに次の手順を実行。ベストの手順は操作中のキャラクターに働く：1回目で足元に遠隔IEDを設置、2回目で起爆、3回目で着ている戦術IEDベストを起爆（IEDベスト > 起爆と同じ）。ファイルを編集・保存すると手順を変えたり再実行できる。終わった手順はそれまで再開しない。"],
        [Help17, "Самодельный карабин (стрельба через WASD & Controller Support): магазин на 10 патронов, перезаряжается сам из ваших самодельных патронов. Ваши персонажи стреляют из него только по вашей команде, а пока он экипирован, они в пассивном и защитном режиме: стоят на месте, не бьют и только блокируют (Настройки > Моды: «Carbine fires only on your command»). «Carbine feel»: Lethal (по умолчанию) — урон в полтора раза больше, выстрел в голову её разрывает, сильное попадание может оторвать руку или ногу (если позволяет настройка расчленения игры), выстрел каждые 0,15 с; Game — урон и перезарядка самого арбалета; Custom — ползунки. «Carbine full auto» — огонь, пока держите кнопку.", "废料卡宾枪（用 WASD & Controller Support 射击）：10发弹匣，用你携带的废料子弹自动装填。你自己的角色只在你开火时射击，装备期间处于被动和防御模式：原地不动，从不出手，只格挡（设置 > 模组：“Carbine fires only on your command”）。“Carbine feel”：Lethal（默认）伤害1.5倍，爆头，大伤害可打断手臂或腿（游戏的肢解设置允许时），每0.15秒一发；Game 为弩自身的伤害和装填；Custom 使用滑块。“Carbine full auto”按住开火持续射击。", "スクラップカービン（WASD & Controller Support で撃つ）：10発マガジン、携帯するスクラップ弾から自動で装填。自分のキャラクターはあなたが撃ったときだけ撃ち、装備中はパッシブと防御になる：その場に留まり、攻撃せず防御するだけ（設定 > Mods：「Carbine fires only on your command」）。「Carbine feel」：Lethal（既定）はダメージ1.5倍、頭への命中で頭が弾け、大きな命中で腕や脚が飛ぶ（ゲームの欠損設定が許す場合）、0.15秒ごとに発射。Game はクロスボウ本来のダメージと装填。Custom はスライダー。「Carbine full auto」は押している間撃ち続ける。"],
        [Help9, "Взрывы дают ударную волну и освещают всё рядом, а вблизи встряхивают экран. Волны и тряску можно отключить в Настройки > Моды.", "爆炸会产生冲击波并照亮周围，近处还会震动画面。可在“设置 > 模组”中关闭冲击波和震动。", "爆発は衝撃波を広げて周囲を照らし、近いと画面が揺れる。衝撃波と揺れは設定 > Mods で切れる。"],
        [Help5, "Дальность: пушка 10-150 м, гаубица 20-330 м, катапульта 35-210 м, ракеты 20-220 м, зенитка 180 м. Shift+B открывает и закрывает это окно.", "射程：野战炮 10-150 米，榴弹炮 20-330 米，投石机 30-210 米，火箭 20-220 米，高射炮 180 米。Shift+B 开关本窗口。", "射程：野砲10-150 m、榴弾砲20-330 m、投石機30-210 m、ロケット20-220 m、高射砲180 m。Shift+Bでこの窓を開閉。"],
    ];

    public const string Help1 = "Place a gun: select a character, right-click the ground and choose a gun. The gun faces away from your character.";
    public const string Help2 = "Man it: right-click the gun and Man the gun, or press the button in this window. A gun with nobody on it never fires.";
    public const string Help3 = "Flak shoots flyers on its own. For the field gun, howitzer, catapult and rocket launcher press Choose spot, then click the ground. Red text means out of range.";
    public const string Help4 = "The rocket launcher holds 6 rockets, then the crew restocks for 20 s. With no spot chosen it fires guided rockets at flyers first, then rockets at enemies on the ground.";
    public const string Help6 = "Job: Shift on Man the gun, or Man this gun as a job, puts it on the job list; the character comes back to the gun after a knockout or an order of yours. Leave, removing the job or taking the gun down ends it.";
    public const string Help7 = "Hauling: Pick up the gun, then right-click the ground to set it down. The carrier runs slower and the gun cannot fire; if they go down it stays on the ground. A save made while carrying loads with the gun standing where the carrier was.";
    public const string Help8 = "Firing by hand: the twin flak fires every 0.3 s and helps your aim when you are close to the lead on a target. A gunner on the job fires by itself until you shoot, and takes over again 5 s after your last shot.";
    public const string Help9 = "Blasts send out a shockwave and light up what is near, and jolt the screen when close. Settings > Mods turns the shockwaves and the jolt off.";
    public const string Help10 = "Tactical IED Vest: anyone who wears it carries a charge on the chest. Your own people set it off from the IED VEST tab (press twice); anyone else's goes when an enemy comes close. With the dead-man switch on (Settings > Mods), it goes when its wearer is knocked out or killed. The blast is a big IED's, in the wearer's name, and the vest is spent.";
    public const string Help14 = "Loitering drone: select a character, right-click the ground: \"Launch a drone to circle here\". It climbs to about 110 m and circles the spot for eight minutes with four guided missiles; enemy flak can shoot it down, and out of fuel it flies home. Right-click the ground again: \"Drone: open the CRT feed\" (or the console \"air drone feed\", or a NarkOS terminal's \"drone feed\"). In the feed the mouse turns the camera, the wheel zooms, left click fires, right click switches the guidance: LASER (the missile homes on the crosshair: keep it on the target), LOCK-ON (fire and forget at whoever stands under the crosshair) or STEER (the view rides the missile and the mouse flies it in). Esc, a walking key or the pad's B leaves the feed. Needs PZA's Director's Kit.";
    public const string Help15 = "Gas missile: from a silo, right-click a spot and choose \"Launch a gas missile at this spot\". It bursts small and leaves a yellow-green poison cloud for about two and a half minutes, spreading from 30 to 70 m and thinning. Anyone inside takes the game's own poison gas: armour with gas protection cuts it, and fishmen, robots and skeletons are immune.";
    public const string Help12 = "Missile aftermath: for about five minutes after a missile lands, the town around it lies in ruins (those near the impact fall, those further out are left damaged; not shops, bars or what a player owns, and the ruins stay in the save), a brown-green dust haze settles low over the place (walk in and it closes around you), the sky darkens nearby, fires smoulder in the ruins and ash falls. Settings > Mods: \"Missile aftermath\" turns it all off, \"Aftermath strength\" makes it thinner or thicker, and \"Aftermath: ruins / haze / darker sky / fires / falling ash\" switch each part.";
    public const string Help16 = "Cue sheets (for recordings; they work with the HUD hidden, F7, and not while typing): Shift + = (or Shift + Numpad+) runs behemoth_cue.txt, Shift + - (or Shift + Numpad-) runs vest_cue.txt, both in the mod folder. Each press runs the next step. The vest run acts for the character you steer: press 1 plants an IED on command at their feet, press 2 sets it off, press 3 sets off the Tactical IED Vest they wear (as IED VEST > Detonate). Edit a file and save it to change or rerun its steps; a finished run does not start again until then.";
    public const string Help17 = "Scrap Carbine (fired with WASD & Controller Support): a 10-round magazine that reloads itself from the Scrap Rounds you carry. Your own characters shoot it only when you fire, and while it is equipped they are set Passive and Block: they stay put, never swing and only block (Settings > Mods: \"Carbine fires only on your command\"). \"Carbine feel\": Lethal (the default) does one and a half times the damage, bursts heads on a head shot, can take an arm or leg off on a big hit (the game's Dismemberment setting permitting) and fires every 0.15 s; Game is the crossbow's own damage and reload; Custom uses the sliders. \"Carbine full auto\" keeps firing while you hold fire.";
    public const string Help13 = "Console (the game's console): \"air help\" lists the subcommands. Anyone: air status, air charges, air settings. Admins (single player, or a server's admins on its multiplayer/pza-admins.txt): air on | off, air reset [--yes], air reload, air clear. Every admin command is logged on the server.";
    public const string Help11 = "Missile silo: right-click the ground with a character selected and place one. Then right-click a spot at least 300 m away: \"Launch the missile at this spot\" (or launch from a NarkOS terminal, anywhere on the map). The hatch opens, the missile climbs out and arcs over the map (about 30 s at 1 km, 2 minutes at 25 km; \"Follow your shots\" follows it; Esc, a right click or a walking key hands the camera back) and lands with a city-scale blast. The silo reloads in 2 minutes; two missiles in flight at most.";
    public const string Help5 = "Ranges: field gun 10-150 m, howitzer 20-330 m, catapult 35-210 m, rockets 20-220 m, flak 180 m. Shift+B opens and closes this window.";

    public static void Register(global::Meitou.Modding.ModContext context)
    {
        string[] languages = ["ru_RU", "zh_CN", "ja_JP"];
        for (int i = 0; i < languages.Length; i++)
        {
            int column = i + 1;
            context.AddTranslations(languages[i], Table.Select(r => KeyValuePair.Create(r[0], r[column])).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
        }
    }
}

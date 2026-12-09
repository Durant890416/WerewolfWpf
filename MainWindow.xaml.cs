using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WerewolfWpf;

public enum RoleType
{
    Seer,       // 預言家
    Witch,      // 女巫
    Hunter,     // 獵人
    Idiot,      // 白癡
    Villager,   // 村民
    Werewolf,   // 普通狼人
    WolfKing    // 狼王
}

public enum DeathReason
{
    None,
    WolfKill,   // 狼刀（獵人可開槍）
    WitchPoison,// 女巫毒（獵人、狼王皆不可開槍）
    Exiled,     // 白天放逐（白癡免死；獵人、狼王可開槍）
    HunterShot, // 被獵人/狼王開槍帶走（狼王可再連鎖開槍）
    WolfExplode // 普通狼人白天自爆
}

public sealed class Player
{
    public int Seat { get; init; }
    public string Name { get; set; } = "";
    public RoleType Role { get; set; }
    public bool IsAlive { get; set; } = true;
    public DeathReason DeathReason { get; set; } = DeathReason.None;
    public bool IsIdiotRevealed { get; set; }
    public bool IsSheriff { get; set; }

    public bool IsWolfFaction => Role is RoleType.Werewolf or RoleType.WolfKing;
    public bool IsGodFaction => Role is RoleType.Seer or RoleType.Witch or RoleType.Hunter or RoleType.Idiot;
    public bool IsVillagerFaction => Role == RoleType.Villager;

    public bool CanShootNow()
    {
        if (Role == RoleType.Hunter)
            return DeathReason is DeathReason.WolfKill or DeathReason.Exiled or DeathReason.HunterShot;
        if (Role == RoleType.WolfKing)
            return DeathReason is DeathReason.Exiled or DeathReason.HunterShot;
        return false;
    }
}

public partial class MainWindow : Window
{
    private readonly List<Player> _players = new();
    private readonly List<string> _godLogs = new();
    private readonly Dictionary<RoleType, int> _remainingQuota = new()
    {
        { RoleType.Seer, 1 },
        { RoleType.Hunter, 1 },
        { RoleType.Witch, 1 },
        { RoleType.Idiot, 1 },
        { RoleType.Villager, 4 },
        { RoleType.Werewolf, 3 },
        { RoleType.WolfKing, 1 }
    };

    private readonly RoleType[] _fixedRoleMenu =
    [
        RoleType.Seer,
        RoleType.Witch,
        RoleType.Hunter,
        RoleType.Idiot,
        RoleType.Villager,
        RoleType.Werewolf,
        RoleType.WolfKing
    ];

    private int _setupSeat = 1;
    private int _dayCount = 0;
    private bool _hasAntidote = true;
    private bool _hasPoison = true;

    // 夜晚暫存狀態
    private int? _wolfTargetSeat;
    private bool _savedByWitch;
    private int? _poisonTargetSeat;
    private List<Player> _nightDeaths = new();

    // 警長競選暫存狀態
    private readonly HashSet<int> _sheriffCandidates = new();
    private readonly HashSet<int> _sheriffNeverRan = new();
    private List<int> _sheriffVoters = new();
    private int _voterIndex = 0;
    private int _sheriffVoteRound = 1;
    private Dictionary<int, int> _sheriffTally = new();

    // 開槍 / 警徽移交佇列
    private readonly Queue<Player> _badgeTransferQueue = new();
    private readonly Queue<Player> _shooterQueue = new();
    private Action? _afterSpecialActionsCallback;

    // 防窺遮罩解除後的回呼
    private Action? _onOverlayUnlocked;

    public MainWindow()
    {
        InitializeComponent();
        BuildRoleButtons();
        StartSetupSeat(1);
    }

    private void LogGod(string msg) => _godLogs.Add(msg);

    private void Broadcast(string msg) => TxtBroadcast.Text = msg;

    private void RefreshAliveBar()
    {
        if (_players.Count == 0)
        {
            TxtAliveSummary.Text = "尚未完成 12 人身分登記。";
            return;
        }

        var alive = _players.Where(p => p.IsAlive).OrderBy(p => p.Seat).Select(p =>
        {
            var tags = new List<string>();
            if (p.IsSheriff) tags.Add("警長");
            if (p.IsIdiotRevealed) tags.Add("白癡已翻");
            string suffix = tags.Count > 0 ? $"[{string.Join("/", tags)}]" : "";
            return $"{p.Seat}號({p.Name}){suffix}";
        });

        TxtAliveSummary.Text = "存活玩家：" + string.Join("、", alive);
    }

    // 防窺黑幕
    private void ShowPrivacyOverlay(string message, Action afterUnlock)
    {
        TxtOverlayMessage.Text = message;
        _onOverlayUnlocked = afterUnlock;
        PrivacyOverlay.Visibility = Visibility.Visible;
    }

    private void BtnUnlockOverlay_Click(object sender, RoutedEventArgs e)
    {
        PrivacyOverlay.Visibility = Visibility.Collapsed;
        var cb = _onOverlayUnlocked;
        _onOverlayUnlocked = null;
        cb?.Invoke();
    }

    // =========================================================
    // 1. 身分登記（12 人固定選單、防偷看）
    // =========================================================
    private void BuildRoleButtons()
    {
        GridRoleButtons.Children.Clear();
        foreach (var role in _fixedRoleMenu)
        {
            var btn = new Button
            {
                Content = RoleName(role),
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2B3548")),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = role
            };
            btn.Click += RoleButton_Click;
            GridRoleButtons.Children.Add(btn);
        }
    }

    private void StartSetupSeat(int seat)
    {
        _setupSeat = seat;
        TxtPhaseTitle.Text = "身分登記階段";
        TxtSetupSeat.Text = $"第 {seat} / 12 位玩家登記";
        TxtPlayerName.Text = "";
        Broadcast($"請 {seat} 號玩家輸入暱稱並選擇職業，選完後將自動鎖定防窺畫面。");
        PanelSetup.Visibility = Visibility.Visible;
        PanelAction.Visibility = Visibility.Collapsed;
        PanelGameOver.Visibility = Visibility.Collapsed;
        RefreshAliveBar();
    }

    private void RoleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not RoleType chosenRole) return;

        if (_remainingQuota[chosenRole] <= 0)
        {
            MessageBox.Show("此選項目前無法選擇，請重新選擇其他職業。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _remainingQuota[chosenRole]--;
        string rawName = TxtPlayerName.Text.Trim();
        string name = string.IsNullOrEmpty(rawName) ? $"{_setupSeat}號" : rawName;

        _players.Add(new Player
        {
            Seat = _setupSeat,
            Name = name,
            Role = chosenRole
        });

        int nextSeat = _setupSeat + 1;
        if (nextSeat <= 12)
        {
            ShowPrivacyOverlay($"已登記 {_setupSeat} 號玩家，請交給第 {nextSeat} 位玩家", () => StartSetupSeat(nextSeat));
        }
        else
        {
            LogGod("12 位玩家身分登記完成，遊戲正式開始。");
            ShowPrivacyOverlay("12 位玩家皆已登記完成，準備進入第 1 夜", StartNight);
        }
    }

    // =========================================================
    // 2. 夜晚階段
    // =========================================================
    private void StartNight()
    {
        _dayCount++;
        _wolfTargetSeat = null;
        _savedByWitch = false;
        _poisonTargetSeat = null;
        _nightDeaths = new List<Player>();

        PanelSetup.Visibility = Visibility.Collapsed;
        PanelAction.Visibility = Visibility.Visible;
        PanelGameOver.Visibility = Visibility.Collapsed;

        TxtPhaseTitle.Text = $"第 {_dayCount} 夜";
        RefreshAliveBar();
        StartWolfPhase();
    }

    private void StartWolfPhase()
    {
        var aliveWolves = _players.Where(p => p.IsAlive && p.IsWolfFaction).ToList();
        string wolfHint = aliveWolves.Count > 0
            ? $"存活狼人：{string.Join("、", aliveWolves.Select(w => $"{w.Seat}號({RoleName(w.Role)})"))}"
            : "（場上已無存活狼人，請點「空刀 / 跳過」保持流程一致）";

        Broadcast(_dayCount == 1
            ? "天黑請閉眼。狼人請睜眼，確認彼此身分與狼王位置，並選擇擊殺目標。"
            : "天黑請閉眼。狼人請睜眼，請選擇今晚要擊殺的目標。");

        RenderSeatGrid(
            prompt: $"【狼人行動】{wolfHint}\n請點選要擊殺的存活玩家座號：",
            filterAliveOnly: true,
            onSeatClicked: seat =>
            {
                _wolfTargetSeat = seat;
                LogGod($"第 {_dayCount} 夜狼人選擇擊殺 {seat} 號。");
                ShowPrivacyOverlay("狼人請閉眼，準備進入預言家階段", StartSeerPhase);
            },
            extraButtons: new[]
            {
                MakeButton("空刀 / 跳過", "#4B5563", () =>
                {
                    _wolfTargetSeat = null;
                    LogGod($"第 {_dayCount} 夜狼人選擇空刀。");
                    ShowPrivacyOverlay("狼人請閉眼，準備進入預言家階段", StartSeerPhase);
                })
            });
    }

    private void StartSeerPhase()
    {
        var seer = _players.FirstOrDefault(p => p.Role == RoleType.Seer);
        if (seer is not { IsAlive: true })
        {
            LogGod($"第 {_dayCount} 夜預言家已出局，跳過查驗階段。");
            StartWitchAntidotePhase();
            return;
        }

        Broadcast("預言家請睜眼，請選擇今晚要查驗的對象。");

        RenderSeatGrid(
            prompt: "【預言家查驗】請點選一名存活玩家座號查驗陣營：",
            filterAliveOnly: true,
            onSeatClicked: seat =>
            {
                var target = FindPlayer(seat)!;
                string res = target.IsWolfFaction ? "【狼人】" : "【好人】";
                LogGod($"第 {_dayCount} 夜預言家查驗 {seat} 號，結果為 {res}。");
                ShowPrivacyOverlay($"查驗結果：{seat} 號玩家是 {res}\n（確認後請交還／遮罩，準備進入女巫階段）", StartWitchAntidotePhase);
            });
    }

    private void StartWitchAntidotePhase()
    {
        var witch = _players.FirstOrDefault(p => p.Role == RoleType.Witch);
        bool witchAlive = witch is { IsAlive: true };
        if (!witchAlive)
        {
            LogGod($"第 {_dayCount} 夜女巫已出局，跳過解藥與毒藥階段。");
            StartHunterCheckPhase();
            return;
        }

        Broadcast("女巫請睜眼。");
        GridSeatButtons.Children.Clear();
        PanelExtraButtons.Children.Clear();

        string info = $"【女巫解藥階段】解藥：{(_hasAntidote ? "有（不可自救）" : "已用完")}｜毒藥：{(_hasPoison ? "有" : "已用完")}\n";

        if (witchAlive && _hasAntidote)
        {
            if (_wolfTargetSeat.HasValue)
            {
                bool isSelf = witch!.Seat == _wolfTargetSeat.Value;
                info += isSelf
                    ? $"今晚被狼人擊殺的是 {_wolfTargetSeat.Value} 號（即女巫本人，規則不可自救）。"
                    : $"今晚被狼人擊殺的是 {_wolfTargetSeat.Value} 號，是否使用解藥救人？";

                TxtActionPrompt.Text = info;
                if (!isSelf)
                {
                    PanelExtraButtons.Children.Add(MakeButton("使用解藥救人", "#059669", () =>
                    {
                        _savedByWitch = true;
                        _hasAntidote = false;
                        LogGod($"第 {_dayCount} 夜女巫使用解藥救了 {_wolfTargetSeat.Value} 號。");
                        StartWitchPoisonPhase(usedAntidoteNow: true);
                    }));
                }
                PanelExtraButtons.Children.Add(MakeButton("不使用解藥", "#4B5563", () => StartWitchPoisonPhase(usedAntidoteNow: false)));
                return;
            }
            else
            {
                info += "今晚無人被狼人擊殺。";
            }
        }
        else
        {
            info += "（今晚不顯示刀口資訊）";
        }

        TxtActionPrompt.Text = info;
        PanelExtraButtons.Children.Add(MakeButton("下一步（毒藥階段）", "#374151", () => StartWitchPoisonPhase(usedAntidoteNow: false)));
    }

    private void StartWitchPoisonPhase(bool usedAntidoteNow)
    {
        var witch = _players.FirstOrDefault(p => p.Role == RoleType.Witch);
        bool witchAlive = witch is { IsAlive: true };
        bool canUsePoison = witchAlive && _hasPoison && !usedAntidoteNow;

        if (!canUsePoison)
        {
            TxtActionPrompt.Text = "【女巫毒藥階段】本階段結束，請點擊下方按鈕閉眼。";
            GridSeatButtons.Children.Clear();
            PanelExtraButtons.Children.Clear();
            PanelExtraButtons.Children.Add(MakeButton("女巫請閉眼", "#374151", () =>
                ShowPrivacyOverlay("女巫請閉眼，準備確認獵人狀態", StartHunterCheckPhase)));
            return;
        }

        RenderSeatGrid(
            prompt: "【女巫毒藥】請點選要毒殺的存活玩家座號，或點「不使用毒藥」：",
            filterAliveOnly: true,
            onSeatClicked: seat =>
            {
                _poisonTargetSeat = seat;
                _hasPoison = false;
                LogGod($"第 {_dayCount} 夜女巫使用毒藥毒殺 {seat} 號。");
                ShowPrivacyOverlay("女巫請閉眼，準備確認獵人狀態", StartHunterCheckPhase);
            },
            extraButtons: new[]
            {
                MakeButton("不使用毒藥", "#4B5563", () =>
                    ShowPrivacyOverlay("女巫請閉眼，準備確認獵人狀態", StartHunterCheckPhase))
            });
    }

    private void StartHunterCheckPhase()
    {
        // 結算夜晚死亡狀態（第一天先不公布死訊，等警長競選完）
        if (_wolfTargetSeat.HasValue && !_savedByWitch)
        {
            var target = FindPlayer(_wolfTargetSeat.Value);
            if (target is { IsAlive: true })
            {
                KillPlayer(target, DeathReason.WolfKill, $"第 {_dayCount} 夜被狼人擊殺");
                _nightDeaths.Add(target);
            }
        }

        if (_poisonTargetSeat.HasValue)
        {
            var pTarget = FindPlayer(_poisonTargetSeat.Value);
            if (pTarget is { IsAlive: true })
            {
                KillPlayer(pTarget, DeathReason.WitchPoison, $"第 {_dayCount} 夜被女巫毒殺");
                if (!_nightDeaths.Contains(pTarget)) _nightDeaths.Add(pTarget);
            }
        }

        RefreshAliveBar();
        var hunter = _players.FirstOrDefault(p => p.Role == RoleType.Hunter);
        string statusMsg = "狀態確認中...";
        if (hunter is not null && (hunter.IsAlive || hunter.CanShootNow()))
        {
            statusMsg = hunter.DeathReason != DeathReason.WitchPoison
                ? "你的狀態：【可開槍】（若遭狼刀或放逐出局可發動技能）"
                : "你的狀態：【不可開槍】（你已被女巫毒殺，無法開槍）";
        }

        Broadcast("獵人請睜眼，確認今晚開槍狀態。");
        TxtActionPrompt.Text = $"【獵人狀態確認】\n{statusMsg}";
        GridSeatButtons.Children.Clear();
        PanelExtraButtons.Children.Clear();
        PanelExtraButtons.Children.Add(MakeButton("獵人請閉眼，進入白天", "#2563EB", () =>
        {
            if (_dayCount == 1)
                StartSheriffElection();
            else
                AnnounceNightDeaths();
        }));
    }

    // =========================================================
    // 3. 第一天警長競選（上警、退水、投票、PK、警徽流失）
    // =========================================================
    private void StartSheriffElection()
    {
        TxtPhaseTitle.Text = "第 1 天・警長競選（上警）";
        Broadcast("天亮了，請睜眼。現在開始競選警長，請點選「上警」玩家座號，完成後按「確認上警名單」。");
        _sheriffCandidates.Clear();
        _sheriffNeverRan.Clear();

        RenderMultiToggleGrid(
            prompt: "【上警登記】點選要「上警」的玩家座號（可複選；若無人上警直接按確認）：",
            selectedSeats: _sheriffCandidates,
            confirmText: "確認上警名單",
            onConfirm: () =>
            {
                if (_sheriffCandidates.Count == 0)
                {
                    Broadcast("無人競選警長，本局警徽流失！");
                    LogGod("第 1 天無人上警，警徽流失。");
                    AnnounceNightDeaths();
                    return;
                }

                if (_sheriffCandidates.Count == 12)
                {
                    Broadcast("全體玩家皆上警，無人可投票，本局警徽流失！");
                    LogGod("第 1 天 12 人全上警，警徽流失。");
                    AnnounceNightDeaths();
                    return;
                }

                foreach (var p in _players)
                {
                    if (!_sheriffCandidates.Contains(p.Seat))
                        _sheriffNeverRan.Add(p.Seat);
                }

                LogGod($"第 1 天上警名單：{string.Join("、", _sheriffCandidates.OrderBy(x => x).Select(s => $"{s}號"))}");
                StartSheriffDropoutPhase();
            });
    }

    private void StartSheriffDropoutPhase()
    {
        if (_sheriffCandidates.Count == 1)
        {
            int sole = _sheriffCandidates.First();
            AssignSheriff(sole, "其餘候選人皆退水，直接當選警長");
            AnnounceNightDeaths();
            return;
        }

        Broadcast("請上警玩家依序發言。若有人要「退水」，請點選該座號；發言結束請按「結束發言，開始投票」。");
        GridSeatButtons.Children.Clear();
        PanelExtraButtons.Children.Clear();

        TxtActionPrompt.Text = $"【上警發言與退水】目前警上：{string.Join("、", _sheriffCandidates.OrderBy(x => x).Select(s => $"{s}號"))}\n點選座號可使其退水（退水後無投票權）：";

        foreach (int seat in _sheriffCandidates.OrderBy(x => x))
        {
            var btn = new Button
            {
                Content = $"{seat} 號（點此退水）",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7C2D12")),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            int captured = seat;
            btn.Click += (_, _) =>
            {
                _sheriffCandidates.Remove(captured);
                LogGod($"警長競選期間，{captured} 號玩家退水。");
                StartSheriffDropoutPhase();
            };
            GridSeatButtons.Children.Add(btn);
        }

        PanelExtraButtons.Children.Add(MakeButton("結束發言，開始投票", "#2563EB", () =>
        {
            _sheriffVoters = _sheriffNeverRan.OrderBy(x => x).ToList();
            _sheriffVoteRound = 1;
            _sheriffTally = _sheriffCandidates.ToDictionary(c => c, _ => 0);
            _voterIndex = 0;
            StartSheriffVoteTurn();
        }));
    }

    private void StartSheriffVoteTurn()
    {
        if (_voterIndex >= _sheriffVoters.Count)
        {
            EvaluateSheriffVote();
            return;
        }

        int currentVoter = _sheriffVoters[_voterIndex];
        TxtPhaseTitle.Text = $"警長投票（第 {_sheriffVoteRound} 輪）";
        Broadcast($"請 {currentVoter} 號玩家投票給警上候選人（或點選棄票）。");

        GridSeatButtons.Children.Clear();
        PanelExtraButtons.Children.Clear();
        TxtActionPrompt.Text = $"【警長投票・第 {_sheriffVoteRound} 輪】請 {currentVoter} 號玩家選擇要投給哪一位候選人：";

        foreach (int cand in _sheriffCandidates.OrderBy(x => x))
        {
            var btn = new Button
            {
                Content = $"投給 {cand} 號",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1D4ED8")),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            int capturedCand = cand;
            btn.Click += (_, _) =>
            {
                _sheriffTally[capturedCand]++;
                _voterIndex++;
                StartSheriffVoteTurn();
            };
            GridSeatButtons.Children.Add(btn);
        }

        PanelExtraButtons.Children.Add(MakeButton("棄票", "#4B5563", () =>
        {
            _voterIndex++;
            StartSheriffVoteTurn();
        }));
    }

    private void EvaluateSheriffVote()
    {
        int maxVotes = _sheriffTally.Values.Count > 0 ? _sheriffTally.Values.Max() : 0;
        var top = _sheriffTally.Where(kv => kv.Value == maxVotes).Select(kv => kv.Key).ToList();

        if (maxVotes == 0)
        {
            Broadcast("警長投票全體棄票，本局警徽流失！");
            LogGod("警長投票全體棄票，警徽流失。");
            AnnounceNightDeaths();
            return;
        }

        if (top.Count == 1)
        {
            AssignSheriff(top[0], $"以 {maxVotes} 票當選警長");
            AnnounceNightDeaths();
            return;
        }

        if (_sheriffVoteRound == 1)
        {
            _sheriffCandidates.Clear();
            foreach (int t in top) _sheriffCandidates.Add(t);
            _sheriffVoteRound = 2;
            _sheriffTally = _sheriffCandidates.ToDictionary(c => c, _ => 0);
            _voterIndex = 0;

            MessageBox.Show($"{string.Join("、", top.Select(s => $"{s}號"))} 平票（各 {maxVotes} 票），進入 PK 投票！",
                "平票 PK", MessageBoxButton.OK, MessageBoxImage.Information);
            LogGod($"警長首輪平票：{string.Join("、", top)} 號進入 PK。");
            StartSheriffVoteTurn();
        }
        else
        {
            Broadcast("警長 PK 再次平票，本局警徽流失！");
            LogGod("警長 PK 再次平票，警徽流失。");
            AnnounceNightDeaths();
        }
    }

    private void AssignSheriff(int seat, string reasonLog)
    {
        var sheriff = FindPlayer(seat)!;
        sheriff.IsSheriff = true;
        RefreshAliveBar();
        LogGod($"{seat} 號（{sheriff.Name}）{reasonLog}。");
        MessageBox.Show($"恭喜 {seat} 號玩家當選本局警長！（白天放逐投票計 1.5 票）",
            "警長產生", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // =========================================================
    // 4. 公布死訊、白天放逐、開槍與警徽移交
    // =========================================================
    private void AnnounceNightDeaths()
    {
        TxtPhaseTitle.Text = $"第 {_dayCount} 天・昨夜死訊";
        string deathText = _nightDeaths.Count == 0
            ? "昨晚是平安夜。"
            : $"昨晚死亡的是：{string.Join("、", _nightDeaths.Select(p => p.Seat).OrderBy(_ => Random.Shared.Next()).Select(s => $"{s}號"))} 玩家。";

        var sheriff = _players.FirstOrDefault(p => p.IsAlive && p.IsSheriff);
        string sheriffDir = sheriff is not null ? $"請警長 {sheriff.Seat} 號決定從警左或警右開始發言。" : "";

        Broadcast($"{(_dayCount > 1 ? "天亮了，請睜眼。" : "")}{deathText} {sheriffDir}");

        _badgeTransferQueue.Clear();
        _shooterQueue.Clear();

        foreach (var dead in _nightDeaths)
        {
            if (dead.IsSheriff) _badgeTransferQueue.Enqueue(dead);
            if (dead.Role == RoleType.Hunter && dead.CanShootNow()) _shooterQueue.Enqueue(dead);
        }

        ProcessSpecialQueues(() =>
        {
            if (CheckAndHandleWinner()) return;
            StartDaySpeechPhase();
        });
    }

    private void StartDaySpeechPhase()
    {
        TxtPhaseTitle.Text = $"第 {_dayCount} 天・白天發言";
        Broadcast("請玩家在同一頁面依座號順序輪流發言；普通狼人可在自己的發言時選擇自爆。");
        TxtActionPrompt.Text = "【白天發言】玩家依座號順序發言；普通狼人可按自己座位旁的「自爆」按鈕。";
        GridSeatButtons.Children.Clear();
        PanelExtraButtons.Children.Clear();

        foreach (var player in _players.OrderBy(p => p.Seat))
        {
            var cardGrid = new Grid();
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition());
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var playerLabel = new TextBlock
            {
                Text = $"{player.Seat} 號\n{player.Name}{(player.IsAlive ? "" : "（出局）")}{(player.IsSheriff && player.IsAlive ? "（警長）" : "")}",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = player.IsAlive ? Brushes.White : Brushes.Gray,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            cardGrid.Children.Add(playerLabel);

            if (player.IsAlive && player.Role == RoleType.Werewolf)
            {
                var explodeButton = MakeButton("自爆", "#991B1B", () => ExplodeWerewolf(player));
                explodeButton.Margin = new Thickness(6, 0, 0, 0);
                explodeButton.Padding = new Thickness(10, 6, 10, 6);
                Grid.SetColumn(explodeButton, 1);
                cardGrid.Children.Add(explodeButton);
            }

            GridSeatButtons.Children.Add(new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(player.IsAlive ? "#2B3548" : "#181C24")),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8),
                Margin = new Thickness(6),
                Child = cardGrid
            });
        }

        PanelExtraButtons.Children.Add(MakeButton("發言結束，開始白天放逐投票", "#2563EB", StartDayExilePhase));
    }

    private void ExplodeWerewolf(Player wolf)
    {
        if (!wolf.IsAlive || wolf.Role != RoleType.Werewolf) return;

        KillPlayer(wolf, DeathReason.WolfExplode, $"第 {_dayCount} 天白天發言時自爆");
        RefreshAliveBar();
        LogGod($"第 {_dayCount} 天白天因 {wolf.Seat} 號普通狼人自爆而結束。");

        _badgeTransferQueue.Clear();
        _shooterQueue.Clear();
        if (wolf.IsSheriff)
            _badgeTransferQueue.Enqueue(wolf);

        ProcessSpecialQueues(() =>
        {
            if (CheckAndHandleWinner()) return;
            ShowPrivacyOverlay($"第 {_dayCount} 天因狼人自爆結束，準備進入第 {_dayCount + 1} 夜", StartNight);
        });
    }

    private void StartDayExilePhase()
    {
        TxtPhaseTitle.Text = $"第 {_dayCount} 天・白天放逐投票（警長 1.5 票）";
        Broadcast("請討論並點選白天放逐出局的玩家座號，或點選「平安／無人放逐」。");
        RefreshAliveBar();

        RenderSeatGrid(
            prompt: "【白天放逐】請點選被放逐出局的玩家座號（白癡翻牌免死；警長計 1.5 票）：",
            filterAliveOnly: true,
            onSeatClicked: seat =>
            {
                var target = FindPlayer(seat)!;
                _badgeTransferQueue.Clear();
                _shooterQueue.Clear();

                if (target.Role == RoleType.Idiot && !target.IsIdiotRevealed)
                {
                    target.IsIdiotRevealed = true;
                    RefreshAliveBar();
                    LogGod($"第 {_dayCount} 天 {seat} 號翻出白癡身分免死，失去投票權。");
                    MessageBox.Show($"{seat} 號玩家翻牌亮出【白癡】身分，免除本次放逐，但失去投票權！",
                        "白癡翻牌", MessageBoxButton.OK, MessageBoxImage.Information);
                    if (CheckAndHandleWinner()) return;
                    ShowPrivacyOverlay($"第 {_dayCount} 天結束，準備進入第 {_dayCount + 1} 夜", StartNight);
                    return;
                }

                KillPlayer(target, DeathReason.Exiled, $"第 {_dayCount} 天白天放逐出局");
                if (target.IsSheriff) _badgeTransferQueue.Enqueue(target);
                if (target.CanShootNow()) _shooterQueue.Enqueue(target);

                ProcessSpecialQueues(() =>
                {
                    if (CheckAndHandleWinner()) return;
                    ShowPrivacyOverlay($"第 {_dayCount} 天結束，準備進入第 {_dayCount + 1} 夜", StartNight);
                });
            },
            extraButtons: new[]
            {
                MakeButton("平安／無人放逐", "#4B5563", () =>
                {
                    LogGod($"第 {_dayCount} 天白天無人放逐。");
                    if (CheckAndHandleWinner()) return;
                    ShowPrivacyOverlay($"第 {_dayCount} 天結束，準備進入第 {_dayCount + 1} 夜", StartNight);
                })
            });
    }

    private void ProcessSpecialQueues(Action onDone)
    {
        _afterSpecialActionsCallback = onDone;

        if (_badgeTransferQueue.Count > 0)
        {
            var deadSheriff = _badgeTransferQueue.Dequeue();
            deadSheriff.IsSheriff = false;
            RefreshAliveBar();

            RenderSeatGrid(
                prompt: $"【警徽移交】警長 {deadSheriff.Seat} 號出局！請點選接任警徽的存活玩家，或點「撕毀警徽」：",
                filterAliveOnly: true,
                onSeatClicked: nextSeat =>
                {
                    var next = FindPlayer(nextSeat)!;
                    next.IsSheriff = true;
                    RefreshAliveBar();
                    LogGod($"{deadSheriff.Seat} 號將警徽移交給 {next.Seat} 號（{next.Name}）。");
                    ProcessSpecialQueues(onDone);
                },
                extraButtons: new[]
                {
                    MakeButton("撕毀警徽", "#991B1B", () =>
                    {
                        LogGod($"{deadSheriff.Seat} 號出局時撕毀警徽。");
                        ProcessSpecialQueues(onDone);
                    })
                });
            return;
        }

        if (_shooterQueue.Count > 0)
        {
            var shooter = _shooterQueue.Dequeue();
            RenderSeatGrid(
                prompt: $"【{RoleName(shooter.Role)}開槍】{shooter.Seat} 號擁有開槍資格！請點選帶走目標，或點「放棄開槍」：",
                filterAliveOnly: true,
                onSeatClicked: victimSeat =>
                {
                    var victim = FindPlayer(victimSeat)!;
                    KillPlayer(victim, DeathReason.HunterShot, $"被 {shooter.Seat} 號（{RoleName(shooter.Role)}）開槍帶走");
                    LogGod($"{shooter.Seat} 號開槍帶走了 {victim.Seat} 號。");
                    if (victim.IsSheriff) _badgeTransferQueue.Enqueue(victim);
                    if (victim.CanShootNow()) _shooterQueue.Enqueue(victim);
                    RefreshAliveBar();
                    ProcessSpecialQueues(onDone);
                },
                extraButtons: new[]
                {
                    MakeButton("放棄開槍", "#4B5563", () =>
                    {
                        LogGod($"{shooter.Seat} 號（{RoleName(shooter.Role)}）選擇放棄開槍。");
                        ProcessSpecialQueues(onDone);
                    })
                });
            return;
        }

        _afterSpecialActionsCallback?.Invoke();
    }

    private void KillPlayer(Player p, DeathReason reason, string detail)
    {
        p.IsAlive = false;
        p.DeathReason = reason;
        LogGod($"{detail}：{p.Seat} 號（{p.Name} / {RoleName(p.Role)}）。");
    }

    private bool CheckAndHandleWinner()
    {
        int aliveWolves = _players.Count(p => p.IsAlive && p.IsWolfFaction);
        string? winner = null;
        if (aliveWolves == 0)
            winner = "好人陣營獲勝（所有狼人皆已出局）";
        else
        {
            int aliveGods = _players.Count(p => p.IsAlive && p.IsGodFaction);
            int aliveVillagers = _players.Count(p => p.IsAlive && p.IsVillagerFaction);
            if (aliveGods == 0 || aliveVillagers == 0)
                winner = "狼人陣營獲勝（達成屠邊條件）";
        }

        if (winner is null) return false;

        PanelSetup.Visibility = Visibility.Collapsed;
        PanelAction.Visibility = Visibility.Collapsed;
        PanelGameOver.Visibility = Visibility.Visible;
        TxtPhaseTitle.Text = "遊戲結束";
        TxtWinner.Text = winner;
        Broadcast($"遊戲結束！{winner}");
        RefreshAliveBar();
        OpenGodViewWindow();
        return true;
    }

    // =========================================================
    // 5. 上帝視角視窗（God View）
    // =========================================================
    private void BtnGodView_Click(object sender, RoutedEventArgs e) => OpenGodViewWindow();

    private void OpenGodViewWindow()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== 12 人完整身分與狀態 ===");
        foreach (var p in _players.OrderBy(x => x.Seat))
        {
            var notes = new List<string> { p.IsAlive ? "存活" : "出局" };
            if (p.IsSheriff) notes.Add("警長");
            if (p.IsIdiotRevealed) notes.Add("白癡已翻牌");
            if (!p.IsAlive) notes.Add(DeathReasonText(p.DeathReason));
            sb.AppendLine($"{p.Seat,2}號 | {p.Name} | {RoleName(p.Role)} | {string.Join("、", notes)}");
        }

        sb.AppendLine("\n=== 事件紀錄 ===");
        foreach (var log in _godLogs)
            sb.AppendLine($"• {log}");

        var win = new Window
        {
            Title = "上帝視角（God View）",
            Width = 640,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#111827"))
        };

        var tb = new TextBox
        {
            Text = sb.ToString(),
            IsReadOnly = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas, Microsoft JhengHei UI"),
            FontSize = 14,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1F2937")),
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FDE68A")),
            Padding = new Thickness(14),
            Margin = new Thickness(12)
        };

        win.Content = tb;
        win.Show();
    }

    // =========================================================
    // 介面輔助元件
    // =========================================================
    private void RenderSeatGrid(string prompt, bool filterAliveOnly, Action<int> onSeatClicked, IEnumerable<Button>? extraButtons = null)
    {
        TxtActionPrompt.Text = prompt;
        GridSeatButtons.Children.Clear();
        PanelExtraButtons.Children.Clear();

        foreach (var p in _players.OrderBy(x => x.Seat))
        {
            bool enabled = !filterAliveOnly || p.IsAlive;
            var btn = new Button
            {
                Content = $"{p.Seat} 號\n{p.Name}{(p.IsAlive ? "" : " (出局)")}",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(6),
                IsEnabled = enabled,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(enabled ? "#2B3548" : "#181C24")),
                Foreground = enabled ? Brushes.White : Brushes.Gray,
                BorderThickness = new Thickness(0),
                Cursor = enabled ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow
            };
            int capturedSeat = p.Seat;
            btn.Click += (_, _) => onSeatClicked(capturedSeat);
            GridSeatButtons.Children.Add(btn);
        }

        if (extraButtons is not null)
        {
            foreach (var b in extraButtons)
                PanelExtraButtons.Children.Add(b);
        }
    }

    private void RenderMultiToggleGrid(string prompt, HashSet<int> selectedSeats, string confirmText, Action onConfirm)
    {
        TxtActionPrompt.Text = prompt;
        GridSeatButtons.Children.Clear();
        PanelExtraButtons.Children.Clear();

        foreach (var p in _players.Where(x => x.IsAlive).OrderBy(x => x.Seat))
        {
            bool isSel = selectedSeats.Contains(p.Seat);
            var btn = new Button
            {
                Content = $"{p.Seat} 號\n{p.Name} {(isSel ? "✓" : "")}",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isSel ? "#059669" : "#2B3548")),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            int capturedSeat = p.Seat;
            btn.Click += (_, _) =>
            {
                if (!selectedSeats.Add(capturedSeat))
                    selectedSeats.Remove(capturedSeat);
                RenderMultiToggleGrid(prompt, selectedSeats, confirmText, onConfirm);
            };
            GridSeatButtons.Children.Add(btn);
        }

        PanelExtraButtons.Children.Add(MakeButton(confirmText, "#2563EB", onConfirm));
    }

    private static Button MakeButton(string text, string hexColor, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(8, 0, 0, 0),
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hexColor)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Player? FindPlayer(int seat) => _players.FirstOrDefault(p => p.Seat == seat);

    private static string RoleName(RoleType role) => role switch
    {
        RoleType.Seer => "預言家",
        RoleType.Witch => "女巫",
        RoleType.Hunter => "獵人",
        RoleType.Idiot => "白癡",
        RoleType.Villager => "村民",
        RoleType.Werewolf => "普通狼人",
        RoleType.WolfKing => "狼王",
        _ => role.ToString()
    };

    private static string DeathReasonText(DeathReason reason) => reason switch
    {
        DeathReason.WolfKill => "狼刀",
        DeathReason.WitchPoison => "女巫毒殺",
        DeathReason.Exiled => "白天放逐",
        DeathReason.HunterShot => "開槍帶走",
        DeathReason.WolfExplode => "白天自爆",
        _ => "無"
    };
}
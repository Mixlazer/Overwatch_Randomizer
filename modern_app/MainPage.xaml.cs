using OverwatchRandomizer.Modern.Core;

namespace OverwatchRandomizer.Modern;

public partial class MainPage : ContentPage
{
    private enum AppTab { Randomizer, Game, Counterpicks, Chat }
    private static readonly Color Accent = Color.FromArgb("#FFAC59");
    private static readonly Color Raised = Color.FromArgb("#243143");
    private static readonly Color Stroke = Color.FromArgb("#344154");
    private static readonly Color Muted = Color.FromArgb("#A9B6C7");
    private readonly Random random = new();
    private readonly GameSession session = new();
    private readonly List<string[]> statValues = [];
    private RandomizerMode randomizerMode = RandomizerMode.FiveVsFive;
    private int customCount = 5;
    private List<Role> generatedRoles = [];
    private List<Hero> generatedHeroes = [];
    private readonly List<(Label Role, Image Portrait, Label Name)> randomCards = [];
    private AppTab activeTab;
    private bool english;
    private string counterRank = "gold";
    private CounterpickMode counterMode;
    private int EnemyCount => counterMode == CounterpickMode.SixVsSix ? 6 : 5;
    private readonly string?[] counterEnemySelections = new string?[6];
    private readonly Dictionary<string, CounterpickEngine> counterData = [];
    private IReadOnlyList<CounterpickTeam> counterTeams = [];
    private string[] unscoredEnemies = [];
    private VerticalStackLayout? counterResults;
    private Picker? accelerationPicker;
    private int counterRevision;
    private bool calculatingCounters;
    private bool aiBusy;
    private bool readingStats;
    private readonly List<(string Role, string Text)> chatHistory =
        [("system", "You are a concise Overwatch assistant. Answer in the language used by the user.")];
    private int expandedPlayer = -1;
    private int activePlayer;
    private VerticalStackLayout? playerCards;
    private bool? lastMobile;
    private Label? statusLabel;
    private bool onboardingChecked;

    public MainPage()
    {
        InitializeComponent();
        english = Preferences.Default.Get("language", "ru") == "en";
        LanguagePicker.ItemsSource = new[] { "RU", "EN" };
        LanguagePicker.SelectedIndex = english ? 1 : 0;
        AiLanguagePicker.ItemsSource = new[] { "RU", "EN" };
        AiLanguagePicker.SelectedIndex = english ? 1 : 0;
        session.Start(5, HeroPool.Standard);
        ResetStatValues();
        generatedRoles = GameRules.RandomizerRoles(randomizerMode, customCount, random);
        generatedHeroes = GameRules.HeroesFor(generatedRoles, HeroPool.Standard, random);
        RefreshChrome();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (onboardingChecked) return;
        onboardingChecked = true;
        if (!Preferences.Default.ContainsKey("ai_model_choice_v1") || LocalAiRuntime.Enabled && !LocalAiRuntime.IsInstalled) ShowAiSetup();
    }

    private void ShowAiSetup()
    {
        AiSetupTitle.Text = Tr("Включить функции ИИ?", "Enable AI features?");
        AiSetupDescription.Text = Tr(
            "Выберите локальную ИИ-модель. Обычная Q4_K_M скачивает около 740 МБ. Продвинутая 2B Q4_K_M — около 1,95 ГБ. Рекомендуется Wi-Fi. Данные не отправляются в облако.",
            "Choose a local AI model. Standard Q4_K_M downloads about 740 MB. Advanced 2B Q4_K_M is about 1.95 GB. Wi-Fi is recommended. Data is not sent to the cloud.");
        AiManualButton.Text = Tr("Нет, буду вводить вручную", "No, manual input");
        AiEnableButton.Text = Tr("Обычный ИИ — Q4_K_M", "Standard AI — Q4_K_M");
        AiAdvancedButton.Text = Tr("Продвинутый ИИ 2B — Q4_K_M", "Advanced 2B AI — Q4_K_M");
        AiAdvancedWarning.Text = Tr(
            "Продвинутая модель будет иметь хорошую производительность только на топовом железе.",
            "The advanced model performs well only on high-end hardware.");
        if (AiLanguagePicker.SelectedIndex != (english ? 1 : 0)) AiLanguagePicker.SelectedIndex = english ? 1 : 0;
        AiSetupProgress.IsVisible = AiSetupProgressLabel.IsVisible = false;
        MainLayout.IsVisible = false;
        AiSetupOverlay.IsVisible = true;
    }

    private void ChangeOnboardingLanguage(object? sender, EventArgs e)
    {
        if (!AiSetupOverlay.IsVisible || AiLanguagePicker.SelectedIndex < 0) return;
        english = AiLanguagePicker.SelectedIndex == 1;
        Preferences.Default.Set("language", english ? "en" : "ru");
        LanguagePicker.SelectedIndex = english ? 1 : 0;
        ShowAiSetup();
        RefreshChrome();
    }

    private void ChooseManualAi(object? sender, EventArgs e)
    {
        LocalAiRuntime.SetEnabled(false);
        Preferences.Default.Set("ai_choice_set", true);
        Preferences.Default.Set("ai_model_choice_v1", true);
        AiSetupOverlay.IsVisible = false;
        MainLayout.IsVisible = true;
        RefreshChrome();
        BuildActiveTab();
    }

    private async void ChooseEnableAi(object? sender, EventArgs e) => await EnableAi(AiModelTier.Standard);

    private async void ChooseAdvancedAi(object? sender, EventArgs e) => await EnableAi(AiModelTier.Advanced);

    private async Task EnableAi(AiModelTier tier)
    {
        AiManualButton.IsEnabled = AiEnableButton.IsEnabled = AiAdvancedButton.IsEnabled = false;
        AiLanguagePicker.IsEnabled = false;
        AiSetupProgress.IsVisible = AiSetupProgressLabel.IsVisible = true;
        AiSetupProgressLabel.Text = Tr("Подготовка загрузки…", "Preparing download…");
        try
        {
            LocalAiRuntime.SetModelTier(tier);
            var progress = new Progress<AiDownloadProgress>(value =>
            {
                AiSetupProgress.Progress = value.Fraction;
                AiSetupProgressLabel.Text = $"{Tr("Загрузка модели", "Downloading model")}: {value.Fraction:P0}  ({value.DownloadedMegabytes:0} / {value.TotalMegabytes:0} MB)";
            });
            await LocalAiRuntime.InstallAsync(progress);
            LocalAiRuntime.SetEnabled(true);
            Preferences.Default.Set("ai_choice_set", true);
            Preferences.Default.Set("ai_model_choice_v1", true);
            AiSetupOverlay.IsVisible = false;
            MainLayout.IsVisible = true;
            RefreshChrome();
            BuildActiveTab();
        }
        catch (Exception error)
        {
            LocalAiRuntime.SetEnabled(false);
            AiSetupProgressLabel.Text = Tr($"Не удалось установить ИИ: {error.Message}", $"Could not install AI: {error.Message}");
        }
        finally
        {
            AiManualButton.IsEnabled = AiEnableButton.IsEnabled = AiAdvancedButton.IsEnabled = true;
            AiLanguagePicker.IsEnabled = true;
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0) return;
        var mobile = IsMobile(width);
        ContentStack.Padding = new Thickness(Math.Max(16, (width - 1100) / 2), 20);
        if (lastMobile != mobile)
        {
            lastMobile = mobile;
            EmergencyButton.FontSize = ScreenshotButton.FontSize = mobile ? 11 : 14;
            TitleLabel.Text = mobile ? "OW Randomizer" : "Overwatch Randomizer";
            BuildActiveTab();
        }
    }

    private bool IsMobile(double? width = null) => DeviceInfo.Idiom == DeviceIdiom.Phone || (width ?? Width) < 760;

    private void ShowRandomizer(object? sender, EventArgs e) => ShowTab(AppTab.Randomizer);
    private void ShowGame(object? sender, EventArgs e) => ShowTab(AppTab.Game);
    private void ShowCounterpicks(object? sender, EventArgs e) => ShowTab(AppTab.Counterpicks);
    private void ShowChat(object? sender, EventArgs e) => ShowTab(AppTab.Chat);

    private void ShowTab(AppTab tab)
    {
        if (activeTab == tab) return;
        activeTab = tab;
        RefreshChrome();
        BuildActiveTab();
        _ = BodyScroll.ScrollToAsync(0, 0, false);
    }

    private void BuildActiveTab()
    {
        switch (activeTab)
        {
            case AppTab.Game: BuildGame(); break;
            case AppTab.Counterpicks: BuildCounterpicks(); break;
            case AppTab.Chat: BuildChat(); break;
            default: BuildRandomizer(); break;
        }
    }

    private void ChangeLanguage(object? sender, EventArgs e)
    {
        if (LanguagePicker.SelectedIndex < 0) return;
        var selectedEnglish = LanguagePicker.SelectedIndex == 1;
        if (english == selectedEnglish) return;
        english = selectedEnglish;
        Preferences.Default.Set("language", english ? "en" : "ru");
        RefreshChrome();
        BuildActiveTab();
    }

    private string Tr(string russian, string englishText) => english ? englishText : russian;

    private void RefreshChrome()
    {
        if (LanguagePicker.SelectedIndex != (english ? 1 : 0)) LanguagePicker.SelectedIndex = english ? 1 : 0;
        RandomizerTabButton.Text = Tr("Рандом", "Random");
        GameTabButton.Text = Tr("Игра", "Game");
        CounterTabButton.Text = Tr("Контры", "Counters");
        ChatTabButton.Text = Tr("ИИ-чат", "AI chat");
        RandomizerFooter.IsVisible = activeTab == AppTab.Randomizer;
        GameFooter.IsVisible = activeTab == AppTab.Game;
        CounterFooter.IsVisible = activeTab == AppTab.Counterpicks;
        ChatFooter.IsVisible = activeTab == AppTab.Chat;
        ScreenshotButton.Text = Tr("Скриншот", "Screenshot");
        RolesButton.Text = Tr("Роли", "Roles");
        HeroesButton.Text = Tr("Выбрать героев", "Roll heroes");
        FinishRoundButton.Text = Tr("Новый раунд", "New round");
        EnemyScreenshotButton.Text = ScreenshotButton.Text;
        CalculateCounterButton.Text = Tr("Подобрать составы", "Find teams");
        ChatEntry.Placeholder = Tr("Сообщение локальной модели…", "Message the local model…");
        ChatSendButton.Text = Tr("Отправить", "Send");
        RefreshActions();
    }

    private void RefreshActions()
    {
        var aiEnabled = LocalAiRuntime.Enabled;
        ScreenshotButton.IsEnabled = EnemyScreenshotButton.IsEnabled = ChatSendButton.IsEnabled = aiEnabled && !aiBusy;
        ChatEntry.IsEnabled = aiEnabled;
        if (accelerationPicker is not null) accelerationPicker.IsEnabled = !aiBusy && DeviceInfo.Platform == DevicePlatform.WinUI;
        CalculateCounterButton.IsEnabled = !calculatingCounters;
        FinishRoundButton.IsEnabled = !readingStats;
    }

    private void SetTabState()
    {
        var buttons = new[] { RandomizerTabButton, GameTabButton, CounterTabButton, ChatTabButton };
        for (var index = 0; index < buttons.Length; index++)
        {
            var selected = index == (int)activeTab;
            buttons[index].BackgroundColor = selected ? Raised : Colors.Transparent;
            buttons[index].TextColor = selected ? Accent : Muted;
            buttons[index].BorderColor = selected ? Stroke : Colors.Transparent;
        }
    }

    private void BeginSection(string title)
    {
        ContentStack.Clear();
        randomCards.Clear();
        playerCards = null;
        statusLabel = null;
        counterResults = null;
        accelerationPicker = null;
        SetTabState();
        ContentStack.Add(new Label { Text = title, FontSize = 26, FontFamily = "OpenSansSemibold" });
    }

    private void BuildRandomizer()
    {
        BeginSection(Tr("Случайный состав", "Random lineup"));
        var setup = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
        };
        var modePicker = new Picker
        {
            ItemsSource = new[] { "5v5", "6v6 (2-2-2)", Tr("Открытая 6v6", "Open 6v6"), Tr("Стадион", "Stadium"), Tr("Своя игра", "Custom") },
            SelectedIndex = (int)randomizerMode,
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 44,
            BackgroundColor = Colors.Transparent,
        };
        SemanticProperties.SetDescription(modePicker, Tr("Режим", "Mode"));
        modePicker.SelectedIndexChanged += (_, _) =>
        {
            if (modePicker.SelectedIndex < 0) return;
            randomizerMode = (RandomizerMode)modePicker.SelectedIndex;
            generatedRoles = GameRules.RandomizerRoles(randomizerMode, customCount, random);
            generatedHeroes = GameRules.HeroesFor(generatedRoles, ActiveRandomizerPool(), random);
            BuildRandomizer();
        };
        setup.Add(new VerticalStackLayout { Spacing = 4, Children = { SmallLabel(Tr("Режим", "Mode")), PickerBorder(modePicker) } });
        if (randomizerMode == RandomizerMode.Custom)
        {
            var count = new HorizontalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center };
            var label = new Label { Text = customCount.ToString(), WidthRequest = 24, VerticalTextAlignment = TextAlignment.Center };
            var stepper = new Stepper { Minimum = 1, Maximum = 10, Value = customCount, Increment = 1 };
            stepper.ValueChanged += (_, args) =>
            {
                customCount = (int)args.NewValue;
                generatedRoles = GameRules.RandomizerRoles(randomizerMode, customCount, random);
                generatedHeroes = GameRules.HeroesFor(generatedRoles, ActiveRandomizerPool(), random);
                BuildRandomizer();
            };
            count.Add(new Label { Text = Tr("Игроки", "Players"), TextColor = Muted, VerticalTextAlignment = TextAlignment.Center });
            count.Add(label);
            count.Add(stepper);
            setup.Add(count, 1);
        }
        ContentStack.Add(setup);
        var columns = IsMobile() ? 2 : 3;
        var cards = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        for (var index = 0; index < columns; index++) cards.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var index = 0; index < (generatedRoles.Count + columns - 1) / columns; index++)
            cards.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var index = 0; index < generatedRoles.Count; index++)
            cards.Add(BuildRandomizerCard(), index % columns, index / columns);
        UpdateRandomizerCards();
        ContentStack.Add(cards);
    }

    private View BuildRandomizerCard()
    {
        var role = new Label { FontSize = 12, FontFamily = "OpenSansSemibold" };
        var portrait = new Image { WidthRequest = 64, HeightRequest = 64, Aspect = Aspect.AspectFit };
        var name = new Label
        {
            FontSize = IsMobile() ? 15 : 18,
            FontFamily = "OpenSansSemibold", HorizontalTextAlignment = TextAlignment.Center,
        };
        randomCards.Add((role, portrait, name));
        return new Border { Content = new VerticalStackLayout { Spacing = 5, Padding = 12, Children = { role, portrait, name } } };
    }

    private void UpdateRandomizerCards()
    {
        for (var index = 0; index < randomCards.Count; index++)
        {
            var (label, portrait, name) = randomCards[index];
            var role = generatedRoles[index];
            var hero = generatedHeroes.ElementAtOrDefault(index);
            label.Text = $"{index + 1}  /  {RoleName(role)}";
            label.TextColor = RoleColor(role);
            portrait.IsVisible = hero is not null;
            portrait.Source = hero?.ImageName;
            name.Text = hero?.Name ?? Tr("Герой не выбран", "Hero not rolled");
        }
    }

    private void GenerateRoles(object? sender, EventArgs e)
    {
        generatedRoles = GameRules.RandomizerRoles(randomizerMode, customCount, random);
        generatedHeroes.Clear();
        UpdateRandomizerCards();
    }

    private void GenerateHeroes(object? sender, EventArgs e)
    {
        generatedHeroes = GameRules.HeroesFor(generatedRoles, ActiveRandomizerPool(), random);
        UpdateRandomizerCards();
    }

    private HeroPool ActiveRandomizerPool() => randomizerMode == RandomizerMode.Stadium ? HeroPool.Stadium : HeroPool.Standard;

    private void BuildCounterpicks()
    {
        BeginSection(Tr("Подбор контрпиков", "Counterpick teams"));
        var setup = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 8 };
        var ranks = new[] { "bronze", "silver", "gold", "platinum", "diamond", "master", "grandmaster" };
        var rankNames = english
            ? new[] { "Bronze", "Silver", "Gold", "Platinum", "Diamond", "Master", "Grandmaster" }
            : new[] { "Бронза", "Серебро", "Золото", "Платина", "Алмаз", "Мастер", "Грандмастер" };
        var rank = new Picker { ItemsSource = rankNames, SelectedIndex = Math.Max(0, Array.IndexOf(ranks, counterRank)) };
        rank.SelectedIndexChanged += (_, _) =>
        {
            if (rank.SelectedIndex < 0 || counterRank == ranks[rank.SelectedIndex]) return;
            counterRank = ranks[rank.SelectedIndex];
            InvalidateCounterTeams();
        };
        var mode = new Picker
        {
            ItemsSource = new[] { "5v5", "6v6 (2-2-2)", Tr("Стадион", "Stadium") }, SelectedIndex = (int)counterMode,
            BackgroundColor = Colors.Transparent,
        };
        SemanticProperties.SetDescription(rank, Tr("Ранг", "Rank"));
        SemanticProperties.SetDescription(mode, Tr("Режим", "Mode"));
        mode.SelectedIndexChanged += (_, _) =>
        {
            var selected = (CounterpickMode)Math.Max(0, mode.SelectedIndex);
            if (selected == counterMode) return;
            counterMode = selected;
            if (counterMode == CounterpickMode.Stadium)
                for (var index = 0; index < counterEnemySelections.Length; index++)
                    if (!HeroCatalog.All.Any(hero => hero.Stadium && hero.Name == counterEnemySelections[index]))
                        counterEnemySelections[index] = null;
            InvalidateCounterTeams();
            BuildCounterpicks();
        };
        setup.Add(new VerticalStackLayout { Spacing = 2, Children = { SmallLabel(Tr("Ранг", "Rank")), PickerBorder(rank) } });
        setup.Add(new VerticalStackLayout { Spacing = 2, Children = { SmallLabel(Tr("Режим", "Mode")), PickerBorder(mode) } }, 1);
        ContentStack.Add(setup);
        var enemyGrid = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 8, RowSpacing = 8,
        };
        var heroOptions = new[] { "—" }.Concat(HeroCatalog.All
            .Where(hero => counterMode != CounterpickMode.Stadium || hero.Stadium)
            .Select(hero => hero.Name).Order(StringComparer.OrdinalIgnoreCase)).ToArray();
        for (var index = 0; index < EnemyCount; index++)
        {
            var enemyIndex = index;
            var picker = new Picker { ItemsSource = heroOptions, SelectedIndex = counterEnemySelections[index] is null ? 0 : Array.IndexOf(heroOptions, counterEnemySelections[index]) };
            SemanticProperties.SetDescription(picker, Tr($"Враг {index + 1}", $"Enemy {index + 1}"));
            picker.SelectedIndexChanged += (_, _) =>
            {
                var name = picker.SelectedIndex <= 0 ? null : heroOptions[picker.SelectedIndex];
                if (counterEnemySelections[enemyIndex] == name) return;
                counterEnemySelections[enemyIndex] = name;
                InvalidateCounterTeams();
            };
            var field = new VerticalStackLayout { Spacing = 4, Children = { SmallLabel(Tr($"Враг {index + 1}", $"Enemy {index + 1}")), PickerBorder(picker) } };
            enemyGrid.Add(field, index % 2, index / 2);
        }
        ContentStack.Add(enemyGrid);
        statusLabel = SmallLabel(Tr("Выберите героев или распознайте скриншот.", "Choose heroes or read a screenshot."));
        ContentStack.Add(statusLabel);
        counterResults = new VerticalStackLayout { Spacing = 10 };
        ContentStack.Add(counterResults);
        RenderCounterTeams();
    }

    private void InvalidateCounterTeams()
    {
        counterRevision++;
        counterTeams = [];
        unscoredEnemies = [];
        if (activeTab == AppTab.Counterpicks)
            SetStatus(Tr("Выберите героев и подберите составы.", "Choose enemies and find teams."));
        RenderCounterTeams();
    }

    private void RenderCounterTeams()
    {
        if (counterResults is null) return;
        counterResults.Clear();
        if (unscoredEnemies.Length > 0)
        {
            var names = string.Join(", ", unscoredEnemies);
            counterResults.Add(SmallLabel(counterTeams.Count == 0
                ? Tr($"У CounterPickGG пока нет данных для {names}. Добавьте другого соперника.",
                     $"CounterPickGG has no data for {names} yet. Add another enemy.")
                : Tr($"Составы подобраны без учёта {names}. У CounterPickGG пока нет данных.",
                     $"Teams exclude {names} from scoring because CounterPickGG has no data yet.")));
        }
        if (counterTeams.Count > 0) counterResults.Add(new Label
        {
            Text = Tr("Топ-5 составов без повторения героев", "Top 5 teams without repeated heroes"),
            FontFamily = "OpenSansSemibold", FontSize = 16,
        });
        for (var index = 0; index < counterTeams.Count; index++) counterResults.Add(BuildCounterTeam(index, counterTeams[index]));
    }

    private View BuildCounterTeam(int index, CounterpickTeam team)
    {
        var body = new VerticalStackLayout { Spacing = 7 };
        body.Add(new Label
        {
            Text = $"#{index + 1}  •  {team.Score} {Tr("очков", "points")}", FontFamily = "OpenSansSemibold", TextColor = Accent,
        });
        var columns = IsMobile() ? 3 : team.Picks.Count;
        var heroes = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (var slot = 0; slot < columns; slot++) heroes.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var row = 0; row * columns < team.Picks.Count; row++) heroes.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var indexInTeam = 0;
        foreach (var pick in team.Picks)
        {
            var item = new VerticalStackLayout { Spacing = 2 };
            item.Add(HeroImage(pick.Hero, IsMobile() ? 52 : 62));
            item.Add(new Label { Text = pick.Hero.Name, FontSize = IsMobile() ? 10 : 12, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation });
            item.Add(new Label { Text = $"+{pick.Score}", FontSize = 10, TextColor = RoleColor(pick.Hero.Role), HorizontalTextAlignment = TextAlignment.Center });
            heroes.Add(item, indexInTeam % columns, indexInTeam / columns);
            indexInTeam++;
        }
        body.Add(heroes);
        return new Border { Content = body, Padding = 10 };
    }

    private async void ReadEnemyScreenshot(object? sender, EventArgs e)
    {
        if (aiBusy) return;
        aiBusy = true;
        RefreshActions();
        var revision = counterRevision;
        try
        {
            var file = await AcquireScreenshotAsync(Tr("Команда противника", "Enemy team"));
            if (file is null) return;
            if (activeTab == AppTab.Counterpicks) SetStatus(Tr("ИИ распознаёт состав…", "Reading the enemy team…"));
            var enemies = await LocalVlm.ReadEnemyTeamAsync(file);
            if (revision != counterRevision) return;
            var names = enemies.Where(name => counterMode != CounterpickMode.Stadium || HeroCatalog.All.Any(hero => hero.Stadium && hero.Name == name))
                .Take(EnemyCount).ToArray();
            if (names.Length == 0)
            {
                if (activeTab == AppTab.Counterpicks) SetStatus(Tr("Герои не распознаны", "No heroes recognized"), true);
                return;
            }
            Array.Clear(counterEnemySelections);
            names.CopyTo(counterEnemySelections, 0);
            InvalidateCounterTeams();
            if (activeTab == AppTab.Counterpicks)
            {
                BuildCounterpicks();
                SetStatus(Tr($"Распознано: {string.Join(", ", names)}", $"Detected: {string.Join(", ", names)}"));
            }
        }
        catch (Exception error) { if (activeTab == AppTab.Counterpicks) SetStatus(error.Message, true); }
        finally { aiBusy = false; RefreshActions(); }
    }

    private async void CalculateCounterpicks(object? sender, EventArgs e)
    {
        if (calculatingCounters) return;
        var mode = counterMode;
        var rank = counterRank;
        var revision = counterRevision;
        var enemies = counterEnemySelections.Take(EnemyCount).OfType<string>().Distinct().ToArray();
        if (enemies.Length == 0)
        {
            SetStatus(Tr("Выберите хотя бы одного соперника", "Choose at least one enemy"), true);
            return;
        }
        var summary = Tr($"Соперники: {string.Join(", ", enemies)}", $"Enemies: {string.Join(", ", enemies)}");
        if (counterTeams.Count > 0 || unscoredEnemies.Length > 0)
        {
            SetStatus(summary);
            return;
        }
        calculatingCounters = true;
        RefreshActions();
        try
        {
            if (!counterData.TryGetValue(rank, out var engine))
            {
                engine = await Task.Run(async () =>
                {
                    await using var stream = await FileSystem.Current.OpenAppPackageFileAsync($"counterpicks_pc_competitive_{rank}.json");
                    using var snapshot = await System.Text.Json.JsonDocument.ParseAsync(stream);
                    return new CounterpickEngine(snapshot.RootElement);
                });
                counterData[rank] = engine;
            }
            if (revision != counterRevision) return;
            unscoredEnemies = enemies.Where(name => !engine.HasData(name)).ToArray();
            counterTeams = engine.Calculate(enemies, mode);
            RenderCounterTeams();
            if (activeTab == AppTab.Counterpicks) SetStatus(summary);
        }
        catch (Exception error)
        {
            if (activeTab == AppTab.Counterpicks) SetStatus(Tr($"Расчёт: {error.Message}", $"Calculation: {error.Message}"), true);
        }
        finally { calculatingCounters = false; RefreshActions(); }
    }

    private void BuildChat()
    {
        BeginSection(Tr("Локальный ИИ-чат", "Local AI chat"));
        var acceleration = new Picker
        {
            ItemsSource = new[] { Tr("Авто", "Auto"), "GPU", "CPU" },
            SelectedIndex = (int)LocalAiRuntime.Acceleration,
            IsEnabled = !aiBusy && DeviceInfo.Platform == DevicePlatform.WinUI,
        };
        accelerationPicker = acceleration;
        acceleration.SelectedIndexChanged += (_, _) =>
        {
            if (acceleration.SelectedIndex < 0) return;
            LocalAiRuntime.SetAcceleration((AiAcceleration)acceleration.SelectedIndex);
        };
        ContentStack.Add(new VerticalStackLayout
        {
            Spacing = 2,
            Children = { SmallLabel(Tr("Ускорение ИИ", "AI acceleration")), PickerBorder(acceleration) },
        });
        ContentStack.Add(new Label
        {
            Text = LocalAiRuntime.Enabled
                ? Tr("ИИ работает локально. История хранится только до закрытия приложения.", "AI runs locally. History is kept only until the app closes.")
                : Tr("ИИ отключён. Включите его, чтобы использовать распознавание скриншотов и чат.", "AI is disabled. Enable it to use screenshot recognition and chat."),
            TextColor = Muted, FontSize = 12,
        });
        if (!LocalAiRuntime.Enabled)
        {
            var enable = new Button { Text = Tr("Включить ИИ", "Enable AI"), Style = (Style)Resources["PrimaryButton"] };
            enable.Clicked += (_, _) => ShowAiSetup();
            ContentStack.Add(enable);
            return;
        }
        foreach (var message in chatHistory)
            if (message.Role != "system") AddChatMessage(message);
    }

    private void AddChatMessage((string Role, string Text) message)
    {
        var mine = message.Role == "user";
        ContentStack.Add(new Border
        {
            Content = new Label { Text = message.Text, LineBreakMode = LineBreakMode.WordWrap },
            Padding = 10, BackgroundColor = mine ? Color.FromArgb("#26384A") : Raised,
            HorizontalOptions = mine ? LayoutOptions.End : LayoutOptions.Start,
            MaximumWidthRequest = IsMobile() ? 330 : 720,
        });
    }

    private async void SendChat(object? sender, EventArgs e)
    {
        var text = ChatEntry.Text?.Trim();
        if (string.IsNullOrEmpty(text) || aiBusy || !LocalAiRuntime.Enabled) return;
        aiBusy = true;
        RefreshActions();
        chatHistory.Add(("user", text));
        ChatEntry.Text = string.Empty;
        AddChatMessage(chatHistory[^1]);
        try { chatHistory.Add(("assistant", await LocalVlm.ChatAsync(chatHistory))); }
        catch (Exception error) { chatHistory.Add(("assistant", $"VLM: {error.Message}")); }
        finally
        {
            aiBusy = false;
            RefreshActions();
            if (activeTab == AppTab.Chat)
            {
                AddChatMessage(chatHistory[^1]);
                await BodyScroll.ScrollToAsync(ContentStack, ScrollToPosition.End, false);
            }
        }
    }

    private void BuildGame()
    {
        BeginSection(Tr("Управление матчем", "Match controls"));
        var setup = new Grid
        {
            ColumnDefinitions = IsMobile()
                ? [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)]
                : [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(150), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(150), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8,
        };
        var countPicker = new Picker { ItemsSource = Enumerable.Range(1, 10).Select(value => value.ToString()).ToArray(), SelectedIndex = session.Players.Count - 1 };
        var poolPicker = new Picker
        {
            ItemsSource = new[] { Tr("Обычная", "Standard"), Tr("Стадион", "Stadium") },
            SelectedIndex = session.Pool == HeroPool.Standard ? 0 : 1,
        };
        var apply = new Button { Text = Tr("Применить", "Apply") };
        apply.Clicked += async (_, _) =>
        {
            await StartNewGame(countPicker.SelectedIndex + 1, poolPicker.SelectedIndex == 1 ? HeroPool.Stadium : HeroPool.Standard);
            countPicker.SelectedIndex = session.Players.Count - 1;
            poolPicker.SelectedIndex = (int)session.Pool;
        };
        if (IsMobile())
        {
            setup.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            setup.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            setup.Add(SmallLabel(Tr("Игроки", "Players")), 0, 0);
            setup.Add(SmallLabel(Tr("Пул героев", "Hero pool")), 1, 0);
            setup.Add(PickerBorder(countPicker), 0, 1); setup.Add(PickerBorder(poolPicker), 1, 1); setup.Add(apply, 2, 1);
        }
        else
        {
            setup.Add(SmallLabel(Tr("Игроки", "Players"))); setup.Add(PickerBorder(countPicker), 1); setup.Add(SmallLabel(Tr("Пул героев", "Hero pool")), 2);
            setup.Add(PickerBorder(poolPicker), 3); setup.Add(apply, 4);
        }
        ContentStack.Add(setup);
        statusLabel = SmallLabel(readingStats ? Tr("Распознавание статистики…", "Reading match stats…")
            : Tr("Откройте карточку игрока для выбора героя и ввода статистики.", "Expand a player card to choose a hero or enter stats."));
        ContentStack.Add(statusLabel);
        playerCards = new VerticalStackLayout { Spacing = 10 };
        for (var index = 0; index < session.Players.Count; index++) playerCards.Add(BuildPlayerCard(index));
        ContentStack.Add(playerCards);
        UpdateEmergencyButton();
    }

    private void RefreshPlayerCards(int index, int other = -1)
    {
        if (playerCards is null) return;
        if (other >= 0 && other != index) playerCards[other] = BuildPlayerCard(other);
        playerCards[index] = BuildPlayerCard(index);
        UpdateEmergencyButton();
    }

    private void UpdateEmergencyButton()
    {
        var active = session.Players[Math.Clamp(activePlayer, 0, session.Players.Count - 1)];
        EmergencyButton.Text = $"{Tr("Реролл", "Reroll")} {(active.EmergencyAvailable ? "1/1" : "0/1")}";
        SemanticProperties.SetHint(EmergencyButton, Tr($"Реролл для {active.Name}", $"Reroll for {active.Name}"));
        EmergencyButton.IsEnabled = active.EmergencyAvailable;
    }

    private async Task StartNewGame(int count, HeroPool pool)
    {
        if (readingStats) return;
        var progressed = session.Players.Any(player => player.Points != 0 || !player.EmergencyAvailable) ||
            statValues.Any(values => values.Any(value => value != "0"));
        if (progressed && !await DisplayAlertAsync(Tr("Новая игра", "New game"), Tr("Сбросить очки, наборы и статистику?", "Reset points, choices and stats?"), Tr("Сбросить", "Reset"), Tr("Отмена", "Cancel"))) return;
        if (readingStats) return;
        var names = session.Players.Select(player => player.Name).ToArray();
        session.Start(count, pool, names);
        expandedPlayer = 0;
        activePlayer = 0;
        ResetStatValues();
        BuildGame();
    }

    private View BuildPlayerCard(int playerIndex)
    {
        var player = session.Players[playerIndex];
        var expanded = expandedPlayer == playerIndex;
        var header = new Grid { ColumnDefinitions = { new(48), new(GridLength.Star), new(44) }, ColumnSpacing = 10 };
        header.Add(HeroImage(player.Selected, 48));
        var name = new Entry { Text = player.Name, FontSize = 15, FontFamily = "OpenSansSemibold" };
        SemanticProperties.SetDescription(name, Tr($"Имя игрока {playerIndex + 1}", $"Player {playerIndex + 1} name"));
        name.TextChanged += (_, args) => player.Name = string.IsNullOrWhiteSpace(args.NewTextValue)
            ? Tr($"Игрок {playerIndex + 1}", $"Player {playerIndex + 1}") : args.NewTextValue;
        var summary = SmallLabel($"{player.Selected.Name} · {RoleName(player.Selected.Role)} · {player.Points} {Tr("очк.", "pts")}");
        summary.TextColor = RoleColor(player.Selected.Role);
        header.Add(new VerticalStackLayout { Spacing = 3, Children = { name, summary } }, 1);
        var expand = new Button { Text = expanded ? "⌃" : "⌄", FontSize = 20, Padding = 0 };
        SemanticProperties.SetDescription(expand, expanded ? Tr("Свернуть настройки игрока", "Collapse player controls")
            : Tr("Открыть настройки игрока", "Expand player controls"));
        expand.Clicked += (_, _) =>
        {
            var previous = activePlayer;
            activePlayer = playerIndex;
            expandedPlayer = expanded ? -1 : playerIndex;
            RefreshPlayerCards(playerIndex, previous);
        };
        header.Add(expand, 2);
        var body = new VerticalStackLayout { Spacing = 12, Children = { header } };
        if (expanded) body.Add(BuildPlayerDetails(playerIndex));
        return new Border { Content = body, Padding = 12, Stroke = activePlayer == playerIndex ? Accent : Stroke };
    }

    private View BuildPlayerDetails(int playerIndex)
    {
        var content = new VerticalStackLayout { Spacing = 9 };
        content.Add(BuildHeroChoices(playerIndex));
        var exact = BuildExactPicker(playerIndex);
        content.Add(SmallLabel(Tr("Герой для покупки", "Hero to buy")));
        content.Add(PickerBorder(exact));
        var actions = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 6 };
        actions.Add(ActionButton(Tr("Точно · 140", "Exact · 140"), () => BuyExact(playerIndex, exact)));
        actions.Add(ActionButton(Tr("Роль · 85", "Role · 85"), () => Buy(playerIndex, () => session.BuyRole(playerIndex))), 1);
        actions.Add(ActionButton(Tr("Все · 50", "All · 50"), () => Buy(playerIndex, () => session.BuyFull(playerIndex))), 2);
        content.Add(actions);
        content.Add(BuildStats(playerIndex));
        content.Add(BuildTransfer(playerIndex));
        return content;
    }

    private View BuildHeroChoices(int playerIndex)
    {
        var player = session.Players[playerIndex];
        var choices = new Grid { ColumnSpacing = 5 };
        foreach (var hero in player.Choices)
        {
            var column = choices.ColumnDefinitions.Count;
            choices.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var button = new ImageButton
            {
                Source = hero.ImageName,
                WidthRequest = IsMobile() ? 44 : 54,
                HeightRequest = IsMobile() ? 44 : 54,
                HorizontalOptions = LayoutOptions.Center,
                Padding = 0,
                BackgroundColor = Raised,
                BorderColor = hero == player.Selected ? Accent : Stroke,
                BorderWidth = hero == player.Selected ? 3 : 1,
                CornerRadius = 4,
                Aspect = Aspect.AspectFit,
            };
            SemanticProperties.SetDescription(button, hero.Name);
            button.Clicked += (_, _) =>
            {
                if (player.Selected == hero) return;
                session.Select(playerIndex, hero);
                RefreshPlayerCards(playerIndex);
            };
            choices.Add(button, column);
        }
        return choices;
    }

    private Picker BuildExactPicker(int playerIndex)
    {
        var allowed = HeroCatalog.All.Where(hero => session.Pool == HeroPool.Standard || hero.Stadium).ToArray();
        var selected = session.Players[playerIndex].Selected;
        var picker = new Picker
        {
            ItemsSource = allowed.Select(hero => hero.Name).ToArray(),
            SelectedItem = selected.Name,
            MinimumWidthRequest = 120,
        };
        SemanticProperties.SetDescription(picker, Tr("Герой для покупки", "Hero to buy"));
        return picker;
    }

    private View BuildStats(int playerIndex)
    {
        var labels = english ? new[] { "ELIM", "OBJ", "DMG", "HEAL", "DEATH" } : new[] { "УБ", "ПОГЛ", "УРОН", "ИС", "СОД" };
        var grid = new Grid { ColumnSpacing = 6 };
        for (var index = 0; index < 5; index++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var index = 0; index < labels.Length; index++)
        {
            var field = new VerticalStackLayout { Spacing = 2 };
            field.Add(SmallLabel(labels[index]));
            var statIndex = index;
            var entry = new Entry { Text = statValues[playerIndex][index], Keyboard = Keyboard.Numeric, HorizontalTextAlignment = TextAlignment.Center };
            entry.TextChanged += (_, args) => statValues[playerIndex][statIndex] = args.NewTextValue ?? string.Empty;
            field.Add(entry);
            grid.Add(field, index);
        }
        return grid;
    }

    private View BuildTransfer(int playerIndex)
    {
        var targets = session.Players.Select((player, index) => (player, index)).Where(item => item.index != playerIndex).ToArray();
        if (targets.Length == 0) return SmallLabel(Tr("Для перевода нужен второй игрок", "Transfers require another player"));
        var picker = new Picker { ItemsSource = targets.Select(item => item.player.Name).ToArray(), SelectedIndex = 0 };
        SemanticProperties.SetDescription(picker, Tr("Кому передать", "Recipient"));
        var amount = new Entry { Text = "50", Keyboard = Keyboard.Numeric, Placeholder = Tr("Очки", "Points") };
        var button = new Button { Text = Tr("Передать →", "Transfer →") };
        button.Clicked += (_, _) =>
        {
            if (picker.SelectedIndex < 0 || !int.TryParse(amount.Text, out var value))
            {
                SetStatus(Tr("Введите получателя и целое количество очков", "Choose a recipient and enter whole points"), true);
                return;
            }
            var recipient = targets[picker.SelectedIndex].index;
            var result = session.Transfer(playerIndex, recipient, value);
            if (result.Success) RefreshPlayerCards(playerIndex, recipient);
            SetStatus(result.Message, !result.Success);
        };
        var grid = new Grid { ColumnDefinitions = { new(GridLength.Star), new(IsMobile() ? 64 : 100), new(GridLength.Auto) }, ColumnSpacing = 6 };
        grid.Add(picker); grid.Add(amount, 1); grid.Add(button, 2);
        return grid;
    }

    private Button ActionButton(string text, Action action)
    {
        var button = new Button { Text = text, FontSize = IsMobile() ? 11 : 12, Padding = 6, HeightRequest = 54 };
        button.Clicked += (_, _) => action();
        return button;
    }

    private void Buy(int playerIndex, Func<ActionResult> purchase)
    {
        var result = purchase();
        if (result.Success) RefreshPlayerCards(playerIndex);
        SetStatus(result.Message, !result.Success);
    }

    private void BuyExact(int playerIndex, Picker picker)
    {
        if (picker.SelectedItem is not string heroName)
        {
            SetStatus(Tr("Выберите героя", "Choose a hero"), true);
            return;
        }
        Buy(playerIndex, () => session.BuyExact(playerIndex, HeroCatalog.All.First(hero => hero.Name == heroName)));
    }

    private void EmergencyReroll(object? sender, EventArgs e)
    {
        var result = session.EmergencyReroll(activePlayer);
        if (result.Success) RefreshPlayerCards(activePlayer);
        SetStatus(result.Message, !result.Success);
    }

    private async void LoadScreenshot(object? sender, EventArgs e)
    {
        if (aiBusy) return;
        aiBusy = readingStats = true;
        RefreshActions();
        try
        {
            var file = await AcquireScreenshotAsync(Tr("Таблица матча", "Scoreboard"));
            if (file is null) return;
            if (activeTab == AppTab.Game) SetStatus(Tr("Распознавание статистики…", "Reading match stats…"));
            var names = session.Players.Select(player => player.Name).ToArray();
            var previous = statValues.Select(values => values.ToArray()).ToArray();
            var result = await ScoreboardOcr.ReadAsync(file, names);
            var filled = 0;
            foreach (var (index, stats) in result)
            {
                if (index < 0 || index >= names.Length || names[index] != session.Players[index].Name ||
                    !statValues[index].SequenceEqual(previous[index])) continue;
                statValues[index] =
                [stats.Eliminations.ToString(), FormatObjective(stats.ObjectiveSeconds), stats.Damage.ToString(), stats.Healing.ToString(), stats.Deaths.ToString()];
                filled++;
            }
            if (activeTab == AppTab.Game)
            {
                BuildGame();
                SetStatus(Tr($"Заполнено {filled}/{names.Length}, проверьте значения", $"Filled {filled}/{names.Length}; verify the values"), filled == 0);
            }
        }
        catch (Exception error)
        {
            if (activeTab == AppTab.Game)
                SetStatus(Tr($"VLM: {error.Message}. Доступен ручной ввод", $"VLM: {error.Message}. Manual input is available"), true);
        }
        finally { aiBusy = readingStats = false; RefreshActions(); }
    }

    private async Task<FileResult?> AcquireScreenshotAsync(string title)
    {
        if (DeviceInfo.Platform == DevicePlatform.Android)
        {
            if (!MediaPicker.Default.IsCaptureSupported)
            {
                SetStatus(Tr("Камера недоступна на этом устройстве", "Camera is unavailable on this device"), true);
                return null;
            }
            return await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions
            {
                Title = title, MaximumWidth = 1280, MaximumHeight = 1280,
                CompressionQuality = 85, RotateImage = true,
            });
        }

        var types = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.WinUI] = [".jpg", ".jpeg", ".png", ".heic", ".heif", ".webp", ".bmp"],
        });
        return await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = title, FileTypes = types });
    }

    private async void FinishRound(object? sender, EventArgs e)
    {
        if (readingStats) return;
        IReadOnlyList<int> gains;
        try
        {
            for (var index = 0; index < session.Players.Count; index++)
            {
                var values = statValues[index];
                session.Players[index].Stats = new RoundStats
                {
                    Eliminations = ScoreboardParser.ParseNumber(values[0]),
                    ObjectiveSeconds = ScoreboardParser.ParseObjective(values[1]),
                    Damage = ScoreboardParser.ParseNumber(values[2]),
                    Healing = ScoreboardParser.ParseNumber(values[3]),
                    Deaths = ScoreboardParser.ParseNumber(values[4]),
                };
            }
            gains = session.FinishRound();
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        {
            SetStatus(Tr("Проверьте статистику: допустимы неотрицательные числа и время мм:сс", "Check stats: use non-negative numbers and mm:ss for time"), true);
            return;
        }
        ResetStatValues();
        BuildGame();
        await DisplayAlertAsync(Tr("Раунд завершён", "Round complete"),
            string.Join(Environment.NewLine, session.Players.Select((player, index) => $"{player.Name}: {gains[index]:+0;-0;0}")), Tr("Готово", "Done"));
    }

    private void ResetStatValues()
    {
        statValues.Clear();
        for (var index = 0; index < session.Players.Count; index++) statValues.Add(["0", "0", "0", "0", "0"]);
    }

    private void SetStatus(string text, bool error = false)
    {
        if (statusLabel is null) return;
        statusLabel.Text = text;
        statusLabel.TextColor = error ? Color.FromArgb("#FF6470") : Muted;
    }

    private static Label SmallLabel(string text) => new() { Text = text, TextColor = Muted, FontSize = 12, VerticalTextAlignment = TextAlignment.Center };
    private static Border PickerBorder(Picker picker) => new() { Content = picker, Padding = new Thickness(6, 0) };
    private static Image HeroImage(Hero hero, double size) => new() { Source = hero.ImageName, WidthRequest = size, HeightRequest = size, Aspect = Aspect.AspectFit };
    private string RoleName(Role role) => role switch
    {
        Role.Tank => Tr("Танк", "Tank"), Role.Damage => Tr("Урон", "Damage"), _ => Tr("Поддержка", "Support"),
    };
    private static Color RoleColor(Role role) => role switch
    {
        Role.Tank => Color.FromArgb("#39A8FF"), Role.Damage => Color.FromArgb("#FF5260"), _ => Color.FromArgb("#F3C84B"),
    };
    private static string FormatObjective(int seconds) => seconds >= 60 ? $"{seconds / 60}:{seconds % 60:00}" : seconds.ToString();
}

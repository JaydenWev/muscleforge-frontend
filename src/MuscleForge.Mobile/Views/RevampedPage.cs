using System.Text.Json;
using Microsoft.Maui.Controls.Shapes;
using MuscleForge.Mobile.Services;
using ButtonContentLayout = Microsoft.Maui.Controls.Button.ButtonContentLayout;

namespace MuscleForge.Mobile.Views;

// The revamped app keeps its data on this device; it does not require an account or server.
public sealed class RevampedPage : ContentPage
{
    static readonly Color PageColor = Color.FromArgb("#121419"), Surface = Color.FromArgb("#1D2028"),
        Raised = Color.FromArgb("#292D37"), Outline = Color.FromArgb("#343946"),
        Accent = Color.FromArgb("#FF9850"), AccentSurface = Color.FromArgb("#3C2A21"),
        Ink = Color.FromArgb("#F5F5F7"), Muted = Color.FromArgb("#B3B7C3"),
        RestCompleteColor = Color.FromArgb("#8DE8A8"), CompletedSurface = Color.FromArgb("#163128");
    const string StorageKey = "revamped.training.v1";
    readonly TrainingData data;
    readonly ExerciseCatalog catalog = new();
    Task? catalogInitialization;
    readonly Grid root = new();
    VerticalStackLayout body = new() { Spacing = 16, Padding = new Thickness(20, 18, 20, 24) };
    string tab = "Home";
    Workout? selected;
    DateTime started;
    readonly List<LoggedSet> sets = [];
    readonly List<WorkoutExercise> activeExercises = [];
    readonly List<string> pendingExercises = [];
    bool standaloneWorkout;
    bool workoutInProgress;
    IDispatcherTimer? workoutClock;
    IDispatcherTimer? restClock;
    Label? elapsedLabel;
    Label? restLabel;
    WorkoutSetDraft? restingSet;
    Action? refreshRestSection;
    DateTime restDeadline;
    int restSeconds;
    bool restPaused;

    sealed class WorkoutExercise(string name)
    {
        public string Name { get; } = name;
        public List<WorkoutSetDraft> Drafts { get; } = [new()];
    }

    sealed class WorkoutSetDraft
    {
        public string Weight { get; set; } = "";
        public string Reps { get; set; } = "";
        public LoggedSet? Completed { get; set; }
        public bool RestFinished { get; set; }
    }

    sealed class RestRestartGesture(Action restart) : Android.Views.GestureDetector.SimpleOnGestureListener
    {
        public override bool OnDown(Android.Views.MotionEvent e) => true;
        public override bool OnDoubleTap(Android.Views.MotionEvent e) { restart(); return true; }
        public override void OnLongPress(Android.Views.MotionEvent e) => restart();

        public static void Attach(Label label, Action restart)
        {
            Android.Views.GestureDetector? detector = null;
            void OnTouch(object? sender, Android.Views.View.TouchEventArgs args) =>
                args.Handled = detector is not null && args.Event is { } motion && detector.OnTouchEvent(motion);

            label.HandlerChanged += (_, _) =>
            {
                if (label.Handler?.PlatformView is not Android.Views.View view) return;
                detector = new Android.Views.GestureDetector(view.Context!, new RestRestartGesture(() => label.Dispatcher.Dispatch(restart)));
                view.Touch += OnTouch;
            };
            label.HandlerChanging += (_, args) =>
            {
                if (args.OldHandler?.PlatformView is Android.Views.View view) view.Touch -= OnTouch;
                detector?.Dispose();
                detector = null;
            };
        }
    }

    public RevampedPage()
    {
        NavigationPage.SetHasNavigationBar(this, false);
        Background = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb("#352921"), 0),
                new(Color.FromArgb("#1C2029"), .48f),
                new(PageColor, .88f)
            },
            new Point(1, 0), new Point(.12, 1));
        try { data = JsonSerializer.Deserialize<TrainingData>(Preferences.Default.Get(StorageKey, "")) ?? new(); }
        catch (JsonException) { data = new(); }
        Content = root;
        catalogInitialization = Task.Run(() => catalog.InitializeAsync());
        if (!data.Onboarded) Onboarding(); else ShowTab("Home");
    }

    void Save() => Preferences.Default.Set(StorageKey, JsonSerializer.Serialize(data));
    static Label Text(string text, double size = 14, bool bold = false, Color? color = null) => new() { Text = text, FontSize = size, FontFamily = bold ? "ManropeExtraBold" : "Manrope", TextColor = color ?? Ink, LineHeight = 1.2 };
    static Button Button(string text, Action action, bool primary = false)
    {
        var button = new Button
        {
            Text = text, BackgroundColor = primary ? Accent : Raised, TextColor = primary ? PageColor : Ink,
            BorderColor = Outline, BorderWidth = primary ? 0 : 1, CornerRadius = 14,
            MinimumHeightRequest = 48, Padding = new Thickness(14, 8), FontFamily = "ManropeSemiBold", FontSize = 14
        };
        button.Clicked += (_, _) => action();
        return button;
    }

    static Border Card(View content, Color? color = null) => new()
    {
        BackgroundColor = color ?? Surface, Stroke = new SolidColorBrush(Outline), StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = 16, Content = content
    };

    static Border FeatureCard(View content)
    {
        var card = Card(content);
        card.Background = new LinearGradientBrush(
            new GradientStopCollection { new(Color.FromArgb("#3B2A23"), 0), new(Surface, 1) },
            new Point(0, 0), new Point(1, 1));
        card.Padding = 20;
        return card;
    }

    static Grid Stats(params (string Value, string Caption)[] stats)
    {
        var row = new Grid { ColumnSpacing = 8 };
        foreach (var (value, caption) in stats)
        {
            var column = row.ColumnDefinitions.Count;
            row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var tile = Card(Stack(Text(value, 23, true), Text(caption, 12, color: Muted)));
            tile.Padding = new Thickness(12);
            row.Add(tile, column);
        }
        return row;
    }
    static VerticalStackLayout Stack(params View[] children) { var s = new VerticalStackLayout { Spacing = 8 }; foreach (var v in children) s.Children.Add(v); return s; }
    static Grid Row(View left, View right) { var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 }; g.Add(left); g.Add(right, 1); return g; }

    static void AnimateIn(VisualElement element, double offset = 18)
    {
        element.Opacity = .25;
        element.TranslationY = offset;
        element.Dispatcher.Dispatch(() => new Animation(progress =>
        {
            element.Opacity = .25 + .75 * progress;
            element.TranslationY = offset * (1 - progress);
        }).Commit(element, "Enter", length: 300, easing: Easing.CubicOut));
    }

    Action? dismissDialog;
    Action? screenBack;

    protected override bool OnBackButtonPressed()
    {
        if (dismissDialog is not null) { dismissDialog(); return true; }
        if (screenBack is not null) { screenBack(); return true; }
        return base.OnBackButtonPressed();
    }

    Task<string?> DialogAsync(string title, string? message, string cancel, string[] actions, Entry? entry = null)
    {
        var completion = new TaskCompletionSource<string?>();
        var panel = new VerticalStackLayout { Spacing = 16 };
        panel.Children.Add(Text(title, 20, true));
        if (!string.IsNullOrWhiteSpace(message)) panel.Children.Add(Text(message, 14, color: Muted));
        if (entry != null) panel.Children.Add(new Border
        {
            BackgroundColor = Raised, StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(12, 0), Content = entry
        });
        var overlay = new Grid { BackgroundColor = Color.FromRgba(0, 0, 0, 0.72), Padding = 24 };
        var card = Card(panel);
        card.Stroke = new SolidColorBrush(Color.FromArgb("#414654"));
        card.StrokeThickness = 1;
        card.HorizontalOptions = LayoutOptions.Fill;
        card.VerticalOptions = LayoutOptions.Center;
        card.MaximumWidthRequest = 440;
        overlay.Children.Add(card);
        void Close(string? result)
        {
            if (completion.Task.IsCompleted) return;
            dismissDialog = null;
            entry?.Unfocus();
            root.Children.Remove(overlay);
            completion.TrySetResult(result);
        }
        foreach (var action in actions)
        {
            var result = action;
            panel.Children.Add(Button(action, () => Close(result), primary: true));
        }
        panel.Children.Add(Button(cancel, () => Close(null)));
        dismissDialog = () => Close(null);
        Grid.SetRowSpan(overlay, root.RowDefinitions.Count);
        root.Children.Add(overlay);
        AnimateIn(overlay, offset: 0);
        AnimateIn(card);
        if (entry != null) Dispatcher.Dispatch(() => entry.Focus());
        return completion.Task;
    }

    async Task<string?> PromptAsync(string title, string message, string accept, string cancel,
        int maxLength = -1, Keyboard? keyboard = null, string? initialValue = null)
    {
        var entry = new Entry
        {
            AutomationId = "StyledDialogInput",
            Text = initialValue, TextColor = Colors.White, PlaceholderColor = Muted,
            FontFamily = "Manrope", FontSize = 15, Keyboard = keyboard ?? Keyboard.Default,
            MaxLength = maxLength < 0 ? int.MaxValue : maxLength,
            BackgroundColor = Colors.Transparent
        };
        var result = await DialogAsync(title, message, cancel, [accept], entry);
        return result == accept ? entry.Text : null;
    }

    async Task<bool> AlertAsync(string title, string message, string accept, string cancel) =>
        await DialogAsync(title, message, cancel, [accept]) == accept;

    async Task AlertAsync(string title, string message, string accept) =>
        _ = await DialogAsync(title, message, accept, []);

    Task<string?> ActionSheetAsync(string title, string cancel, string? destruction, params string[] actions) =>
        DialogAsync(title, null, cancel, actions);

    void Page(string title, bool navigation = true, Action? back = null, string? subtitle = null)
    {
        screenBack = back;
        root.Children.Clear(); root.RowDefinitions.Clear();
        body = new VerticalStackLayout { Spacing = 16, Padding = new Thickness(20, 22, 20, 28), VerticalOptions = LayoutOptions.Start };
        root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        if (navigation) root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var scroll = new ScrollView { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
        root.Add(scroll);
        AnimateIn(body);
        if (title.Length > 0)
        {
            var heading = Text(title, back == null ? 31 : 25, true);
            SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
            if (back != null) body.Children.Add(Row(heading, Button("← Back", back)));
            else if (subtitle != null) body.Children.Add(new VerticalStackLayout { Spacing = 2, Children = { heading, Text(subtitle, 14, color: Muted) } });
            else body.Children.Add(heading);
        }
        if (!navigation) return;
        root.Add(NavigationBar(tab), 0, 1);
    }
    Grid NavigationBar(string activeTab)
    {
        var bar = new Grid { BackgroundColor = Surface, Padding = new Thickness(8, 8), ColumnSpacing = 2 };
        string[] labels = ["Home", "Progress", "Workout", "Exercises", "Profile"];
        string[] icons = ["⌂", "▥", "▣", "◈", "◉"];
        for (var i = 0; i < labels.Length; i++)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var name = labels[i];
            var active = activeTab == name;
            var color = active ? Accent : Muted;
            var item = new Button
            {
                Text = name, TextColor = color, FontSize = 10, FontFamily = "ManropeSemiBold",
                BackgroundColor = active ? AccentSurface : Colors.Transparent, CornerRadius = 14,
                MinimumHeightRequest = 52, Padding = new Thickness(0, 4),
                ImageSource = new FontImageSource { Glyph = icons[i], Size = 20, Color = color },
                ContentLayout = new ButtonContentLayout(ButtonContentLayout.ImagePosition.Top, 2)
            };
            if (active) SemanticProperties.SetDescription(item, $"{name}, selected");
            item.Clicked += (_, _) => ShowTab(name);
            bar.Add(item, i);
        }
        var divider = new BoxView { Color = Outline, HeightRequest = 1, Margin = new Thickness(-8, -8, -8, 0), VerticalOptions = LayoutOptions.Start, InputTransparent = true };
        Grid.SetColumnSpan(divider, labels.Length);
        bar.Add(divider);
        return bar;
    }
    void Onboarding()
    {
        Page("", false);
        body.VerticalOptions = LayoutOptions.Center;
        var mark = FeatureCard(new ExerciseGlyph { WidthRequest = 70, HeightRequest = 70 });
        mark.Padding = 6;
        mark.HorizontalOptions = LayoutOptions.Center;
        body.Children.Add(mark);
        body.Children.Add(new Label { Text = "MuscleForge", TextColor = Colors.White, FontSize = 32, FontFamily = "ManropeExtraBold", HorizontalTextAlignment = TextAlignment.Center });
        body.Children.Add(new Label { Text = "Track workouts, build strength, and see progress.", TextColor = Muted, FontSize = 16, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(20, 12, 20, 50) });
        body.Children.Add(Button("Get Started", () => { data.Onboarded = true; Save(); body.VerticalOptions = LayoutOptions.Start; ShowTab("Home"); }, true));
    }
    void ShowTab(string name)
    {
        tab = name; body.VerticalOptions = LayoutOptions.Start;
        switch (name) { case "Home": Home(); break; case "Progress": Progress(); break; case "Workout": Workouts(); break; case "Exercises": Exercises(); break; case "Profile": Profile(); break; }
    }
    void Home()
    {
        Page("Today", subtitle: DateTime.Now.ToString("dddd, MMMM d"));
        var training = Stack(
            Text(workoutInProgress ? "Workout in progress" : "Quick start", 22, true),
            Button(workoutInProgress ? "Resume workout  →" : "Start empty workout  →", workoutInProgress ? LogWorkout : StartEmptyWorkout, true));
        training.Spacing = 14;
        body.Children.Add(FeatureCard(training));
        body.Children.Add(Text("This week", 20, true));
        var week = data.Sessions.Where(s => s.Finished >= DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7))).ToList();
        body.Children.Add(Stats(($"{week.Count}", "Workouts"), ($"{week.Sum(s => s.Sets.Count)}", "Sets"), ($"{week.Sum(s => s.DurationMinutes)} min", "Training")));
        body.Children.Add(Card(Stack(Row(Text("Weekly workout goal", 14, true), Text($"{week.Count} / {data.Goal}", 14, true, Accent)), new ProgressBar { Progress = Math.Min(1, (double)week.Count / Math.Max(1, data.Goal)), ProgressColor = Accent })));
        var latest = data.Workouts.FirstOrDefault();
        body.Children.Add(Card(Stack(Text(latest?.Name ?? "Saved workouts", 18, true), Text(latest == null ? "Save a routine you can use again." : $"{latest.Exercises.Count} exercises", 13, color: Muted), Button(latest == null ? "Create workout" : "View workout  →", () => { if (latest == null) CreateWorkout(); else WorkoutDetail(latest); }))));
        body.Children.Add(Button("Social", Social));
    }
    async void CreateWorkout()
    {
        var name = await PromptAsync("Create workout", "Give your workout a name", "Create", "Cancel", maxLength: 80);
        if (string.IsNullOrWhiteSpace(name)) return;
        var workout = new Workout { Name = name.Trim() }; data.Workouts.Add(workout); Save(); WorkoutDetail(workout);
    }
    void Workouts()
    {
        Page("Workouts");
        body.Children.Add(Button(workoutInProgress ? "▶  Resume workout" : "▶  Start empty workout", workoutInProgress ? LogWorkout : StartEmptyWorkout, true));
        body.Children.Add(Button("＋ Create workout", CreateWorkout));
        body.Children.Add(Button("Browse exercises", () => ShowTab("Exercises")));
        if (data.Workouts.Count == 0) body.Children.Add(Card(Text("Your workouts will appear here. Create one and add exercises to get started.", 14, color: Muted)));
        foreach (var w in data.Workouts.ToList()) body.Children.Add(Card(Row(Stack(Text(w.Name, 16, true), Text($"{w.Exercises.Count} exercises", 12, color: Muted)), Button("Open  ›", () => WorkoutDetail(w)))));
    }
    void WorkoutDetail(Workout workout)
    {
        Page(workout.Name, true, Workouts);
        body.Children.Add(Button(workoutInProgress ? "▶  Resume workout" : "▶  Start Workout", workoutInProgress ? LogWorkout : () => StartWorkout(workout), true));
        body.Children.Add(Text($"{workout.Exercises.Count} exercises", 13, color: Muted));
        foreach (var exercise in workout.Exercises.ToList()) body.Children.Add(Card(Row(Stack(Text(exercise, 15, true), Text("Tap to view exercise", 12, color: Muted)), Button("⋯", async () => { var choice = await ActionSheetAsync(exercise, "Cancel", null, "View details", "Remove"); if (choice == "Remove") { workout.Exercises.Remove(exercise); Save(); WorkoutDetail(workout); } else if (choice == "View details") ExerciseDetail(exercise, () => WorkoutDetail(workout)); }))));
        body.Children.Add(Button("＋ Add exercise", () => Exercises(workout)));
        body.Children.Add(Button("Delete workout", async () => { if (await AlertAsync("Delete workout?", "This removes the workout from your library.", "Delete", "Cancel")) { data.Workouts.Remove(workout); Save(); Workouts(); } }));
    }
    static string Group(string name) => name switch { "Bench Press" or "Incline Bench Press" or "Chest Fly" or "Push Up" or "Dip" => "Chest", "Bent Over Row" or "Lat Pulldown" or "Pull Up" or "Deadlift" => "Back", "Squat" or "Leg Press" or "Lunge" => "Legs", "Overhead Press" or "Lateral Raise" => "Shoulders", _ => "Arms" };
    static string Equipment(string exercise) => exercise switch
    {
        "Bench Press" or "Bent Over Row" or "Squat" or "Deadlift" or "Overhead Press" => "Barbell",
        "Incline Bench Press" or "Chest Fly" or "Lateral Raise" or "Biceps Curl" => "Dumbbell",
        "Lat Pulldown" or "Triceps Extension" => "Cable",
        "Leg Press" => "Machine",
        _ => "Bodyweight"
    };

    static string ExerciseSymbol(string exercise) => exercise switch
    {
        "Lat Pulldown" or "Pull Up" => "↟",
        "Bent Over Row" or "Deadlift" => "↘",
        "Squat" or "Lunge" or "Leg Press" => "♙",
        _ => "dumbbell"
    };

    async void Exercises(Workout? adding = null, bool selectingForSession = false)
    {
        Page(selectingForSession ? "Add exercises" : adding == null ? "Exercises" : "Add exercise",
            !selectingForSession, selectingForSession ? LogWorkout : adding == null ? null : () => WorkoutDetail(adding));
        var requestingBody = body;
        body.Children.Add(Text("Loading exercises…", 13, color: Muted));
        try
        {
            catalogInitialization ??= Task.Run(() => catalog.InitializeAsync());
            await catalogInitialization;
        }
        catch (Exception)
        {
            if (!ReferenceEquals(body, requestingBody)) return;
            body.Children.RemoveAt(body.Children.Count - 1);
            body.Children.Add(Text("Could not load the exercise catalog.", 13, color: Muted));
            body.Children.Add(Button("Try again", () => { catalogInitialization = null; Exercises(adding, selectingForSession); }));
            return;
        }
        if (!ReferenceEquals(body, requestingBody)) return;
        body.Children.RemoveAt(body.Children.Count - 1);
        body.Spacing = 14;
        var counts = Text("", 12, color: Muted);
        if (adding == null && !selectingForSession)
        {
            body.Children.RemoveAt(0);
            var title = Text("Exercises", 27, true);
            var searchShortcut = new Button { Text = "⌕", FontSize = 24, TextColor = Colors.White, BackgroundColor = Surface, CornerRadius = 22, WidthRequest = 44, HeightRequest = 44, Padding = 0, MinimumHeightRequest = 0, AutomationId = "ExerciseSearchShortcut" };
            body.Children.Add(Row(Stack(title, counts), searchShortcut));
            searchShortcut.Clicked += (_, _) => searchEntry?.Focus();
        }

        var search = new Entry { Placeholder = "Search exercises...", TextColor = Colors.White, PlaceholderColor = Muted, BackgroundColor = Colors.Transparent, FontFamily = "Manrope", FontSize = 14, ReturnType = ReturnType.Search, AutomationId = "ExerciseSearchInput" };
        searchEntry = search;
        var searchGrid = new Grid { ColumnDefinitions = { new ColumnDefinition(28), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 4 };
        searchGrid.Add(new Label { Text = "⌕", FontSize = 22, TextColor = Muted, VerticalTextAlignment = TextAlignment.Center, HorizontalTextAlignment = TextAlignment.Center });
        searchGrid.Add(search, 1);
        var searchCard = Card(searchGrid);
        searchCard.Padding = new Thickness(12, 0);
        body.Children.Add(searchCard);

        var filters = new HorizontalStackLayout { Spacing = 8 };
        body.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = filters, HorizontalScrollBarVisibility = ScrollBarVisibility.Never });
        var content = new VerticalStackLayout { Spacing = 12 };
        body.Children.Add(content);
        Button? addSelected = null;
        if (selectingForSession)
        {
            addSelected = Button("Add exercises", () =>
            {
                search.Unfocus();
                foreach (var name in pendingExercises)
                    activeExercises.Add(new WorkoutExercise(name));
                pendingExercises.Clear();
                LogWorkout();
            }, true);
            addSelected.AutomationId = "AddSelectedExercises";
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            root.Add(new Border { BackgroundColor = Surface, StrokeThickness = 0, Padding = new Thickness(20, 10), Content = addSelected }, 0, 1);
        }
        string filter = "All";
        int pageSize = 25;
        string[] groups = ["All", "Chest", "Back", "Shoulders", "Arms", "Legs", "Other"];

        void Refresh()
        {
            if (addSelected != null)
            {
                addSelected.Text = pendingExercises.Count == 0 ? "Select exercises" : $"Add {pendingExercises.Count} {(pendingExercises.Count == 1 ? "exercise" : "exercises")}";
                addSelected.IsEnabled = pendingExercises.Count > 0;
            }
            var availableFavorites = data.Favorites.Select(catalog.FindByName).OfType<Exercise>().ToList();
            counts.Text = $"{catalog.Count()} exercises · {availableFavorites.Count} {(availableFavorites.Count == 1 ? "favorite" : "favorites")}";
            filters.Children.Clear();
            foreach (var group in groups)
            {
                var selectedGroup = group;
                var active = group == filter;
                var chip = new Button { Text = group, FontSize = 12, FontFamily = "ManropeSemiBold", TextColor = active ? PageColor : Color.FromArgb("#D3D5E0"), BackgroundColor = active ? Accent : Surface, BorderColor = active ? Accent : Color.FromArgb("#393E4D"), BorderWidth = 1, CornerRadius = 18, Padding = new Thickness(15, 0), HeightRequest = 34, MinimumHeightRequest = 0, AutomationId = $"ExerciseFilter{group}" };
                chip.Clicked += (_, _) => { filter = selectedGroup; pageSize = 25; Refresh(); };
                filters.Children.Add(chip);
            }
            content.Children.Clear();
            var query = search.Text ?? "";
            var matchingCount = catalog.Count(query, filter);
            var matches = catalog.FindPage(query, filter, pageSize);
            void OpenExercise(string exercise)
            {
                if (selectingForSession)
                {
                    pendingExercises.Add(exercise);
                    Refresh();
                }
                else if (adding == null) ExerciseDetail(exercise, () => Exercises());
                else { adding.Exercises.Add(exercise); Save(); WorkoutDetail(adding); }
            }
            View ExerciseRow(Exercise item, bool favoriteCard)
            {
                var exercise = item.Name;
                var isFavorite = data.Favorites.Contains(exercise);
                var icon = new Border { BackgroundColor = Color.FromArgb("#303541"), Stroke = new SolidColorBrush(Color.FromArgb("#505668")), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 10 }, WidthRequest = 50, HeightRequest = 50, Content = ExerciseImage(item, 50, ExerciseSymbol(exercise)) };
                var title = Text(exercise + (favoriteCard ? "  ★" : ""), 14, true);
                var detail = Text($"{item.MuscleLabel} · {item.EquipmentLabel}", 12, color: Muted);
                var info = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 12, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(0, 4) };
                info.Add(icon); info.Add(Stack(title, detail), 1);
                var infoTap = new TapGestureRecognizer(); infoTap.Tapped += (_, _) => OpenExercise(exercise); info.GestureRecognizers.Add(infoTap);
                var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 2 };
                row.Add(info);
                if (adding == null && !selectingForSession && !favoriteCard)
                {
                    var star = new Button { Text = isFavorite ? "★" : "☆", TextColor = isFavorite ? Accent : Muted, BackgroundColor = Colors.Transparent, FontSize = 22, WidthRequest = 40, HeightRequest = 48, MinimumHeightRequest = 0, Padding = 0, AutomationId = "Favorite" + exercise.Replace(" ", "") };
                    SemanticProperties.SetDescription(star, (isFavorite ? "Remove " : "Add ") + exercise + (isFavorite ? " from favorites" : " to favorites"));
                    star.Clicked += (_, _) => { if (isFavorite) data.Favorites.Remove(exercise); else data.Favorites.Add(exercise); Save(); Refresh(); };
                    row.Add(star, 1);
                }
                var quantity = selectingForSession ? pendingExercises.Count(name => name == exercise) : 0;
                if (quantity > 0)
                {
                    var remove = new Button { Text = "−", TextColor = Muted, BackgroundColor = Colors.Transparent, FontSize = 24, WidthRequest = 40, HeightRequest = 50, MinimumHeightRequest = 0, Padding = 0 };
                    SemanticProperties.SetDescription(remove, "Remove one " + exercise + " from selection");
                    remove.Clicked += (_, _) => { pendingExercises.Remove(exercise); Refresh(); };
                    row.Add(remove, 1);
                }
                var open = new Button { Text = selectingForSession ? (quantity > 0 ? $"+ {quantity}" : "+") : adding == null ? "›" : "+", TextColor = quantity > 0 ? Accent : Muted, BackgroundColor = Colors.Transparent, FontSize = quantity > 0 ? 16 : 24, WidthRequest = quantity > 0 ? 54 : 40, HeightRequest = 50, MinimumHeightRequest = 0, Padding = 0, AutomationId = "Open" + exercise.Replace(" ", "") };
                if (selectingForSession) SemanticProperties.SetDescription(open, $"Add one {exercise} to selection, {quantity} selected");
                open.Clicked += (_, _) => OpenExercise(exercise); row.Add(open, 2);
                return row;
            }
            if (adding == null && !selectingForSession)
            {
                var filterButton = new Button { Text = "Filter ⚙", TextColor = Accent, BackgroundColor = Colors.Transparent, FontFamily = "ManropeSemiBold", FontSize = 12, Padding = 0, MinimumHeightRequest = 0, HeightRequest = 36, AutomationId = "ExerciseFilterMenu" };
                filterButton.Clicked += async (_, _) =>
                {
                    var choice = await ActionSheetAsync("Filter exercises", "Cancel", null, groups);
                    if (choice != null && groups.Contains(choice)) { filter = choice; pageSize = 25; Refresh(); }
                };
                content.Children.Add(Row(Text("Your favorites", 19, true), filterButton));
                var favorites = availableFavorites.Where(item => (filter == "All" || item.FilterGroup == filter) && item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
                if (favorites.Count == 0) content.Children.Add(Card(Text(availableFavorites.Count == 0 ? "Tap ☆ next to an exercise to add it here." : "No favorites match your search.", 13, color: Muted)));
                else foreach (var exercise in favorites) content.Children.Add(Card(ExerciseRow(exercise, true)));
            }
            var section = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            section.Add(Text("All exercises", 19, true)); section.Add(Text("A–Z", 12, true, Accent), 1); content.Children.Add(section);
            if (matches.Count == 0) content.Children.Add(Card(Text("No exercises found.", 13, color: Muted)));
            else
            {
                var rows = new VerticalStackLayout { Spacing = 0 };
                foreach (var exercise in matches)
                {
                    if (rows.Children.Count > 0) rows.Children.Add(new BoxView { HeightRequest = 1, Color = Color.FromArgb("#363B49"), Margin = new Thickness(0, 4) });
                    rows.Children.Add(ExerciseRow(exercise, false));
                }
                content.Children.Add(Card(rows));
                if (matches.Count < matchingCount) content.Children.Add(Button($"Show more ({matches.Count} of {matchingCount})", () => { pageSize += 25; Refresh(); }));
            }
        }
        search.TextChanged += (_, _) => { pageSize = 25; Refresh(); };
        Refresh();
    }

    static View ExerciseImage(Exercise? item, double size, string symbol)
    {
        var grid = new Grid { InputTransparent = true };
        grid.Children.Add(new ExerciseGlyph { Symbol = symbol, WidthRequest = size, HeightRequest = size, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center });
        if (item?.ImageUrl is string url)
            grid.Children.Add(new Image { Source = new UriImageSource { Uri = new Uri(url), CachingEnabled = true }, Aspect = Aspect.AspectFill, InputTransparent = true });
        return grid;
    }

    Entry? searchEntry;

    sealed class ExerciseGlyph : GraphicsView, IDrawable
    {
        public string Symbol { get; init; } = "dumbbell";
        public ExerciseGlyph() { Drawable = this; InputTransparent = true; }
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            var w = dirtyRect.Width; var h = dirtyRect.Height;
            canvas.FontColor = Accent;
            if (Symbol != "dumbbell")
            {
                canvas.FontSize = 29;
                canvas.DrawString(Symbol, 0, 0, w, h, HorizontalAlignment.Center, VerticalAlignment.Center);
                return;
            }
            canvas.FillColor = Accent;
            canvas.FillRoundedRectangle(w * .17f, h * .31f, w * .13f, h * .38f, 2);
            canvas.FillRoundedRectangle(w * .70f, h * .31f, w * .13f, h * .38f, 2);
            canvas.FillRectangle(w * .30f, h * .46f, w * .40f, h * .08f);
        }
    }
    void ExerciseDetail(string exercise, Action back)
    {
        var entry = catalogInitialization?.IsCompletedSuccessfully == true ? catalog.FindByName(exercise) : null;
        var activeTab = "Info";
        string[] tabs = ["Info", "History", "Statistics", "Records"];
        var sessions = data.Sessions
            .Where(session => session.Sets.Any(set => set.Exercise == exercise))
            .OrderByDescending(session => session.Finished).ToList();
        var allSets = sessions.SelectMany(session => session.Sets.Where(set => set.Exercise == exercise)).ToList();

        Border DetailCard(params View[] children) => Card(Stack(children));
        void Render()
        {
            Page("", false);
            body.Children.Clear();
            var header = new Grid { ColumnDefinitions = { new ColumnDefinition(48), new ColumnDefinition(GridLength.Star), new ColumnDefinition(48) }, ColumnSpacing = 4 };
            var backButton = new Button { Text = "‹", TextColor = Colors.White, BackgroundColor = Colors.Transparent, FontSize = 32, Padding = 0, HeightRequest = 48, MinimumHeightRequest = 0, AutomationId = "ExerciseDetailBack" };
            backButton.Clicked += (_, _) => back();
            header.Add(backButton);
            var title = Text(exercise, 20, true); title.HorizontalTextAlignment = TextAlignment.Center; title.VerticalTextAlignment = TextAlignment.Center; title.LineBreakMode = LineBreakMode.TailTruncation; header.Add(title, 1);
            var favorite = data.Favorites.Contains(exercise);
            var star = new Button { Text = favorite ? "★" : "☆", TextColor = favorite ? Accent : Colors.White, BackgroundColor = Colors.Transparent, FontSize = 27, Padding = 0, HeightRequest = 48, MinimumHeightRequest = 0, AutomationId = "ExerciseDetailFavorite" };
            SemanticProperties.SetDescription(star, favorite ? "Remove from favorites" : "Add to favorites");
            star.Clicked += (_, _) => { if (favorite) data.Favorites.Remove(exercise); else data.Favorites.Add(exercise); Save(); Render(); };
            header.Add(star, 2); body.Children.Add(header);
            var hero = new Border { BackgroundColor = Raised, Stroke = new SolidColorBrush(Color.FromArgb("#414654")), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 14 }, HeightRequest = 140, Content = ExerciseImage(entry, 90, ExerciseSymbol(exercise)) };
            body.Children.Add(hero);
            var strip = new Grid { BackgroundColor = Surface, ColumnSpacing = 2, Padding = 3 };
            for (var i = 0; i < tabs.Length; i++)
            {
                var name = tabs[i]; strip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                var selectedTab = name == activeTab;
                var tabButton = new Button { Text = name, FontFamily = "ManropeSemiBold", FontSize = 11, Padding = 0, MinimumHeightRequest = 0, HeightRequest = 40, CornerRadius = 9, BackgroundColor = selectedTab ? Color.FromArgb("#713100") : Colors.Transparent, TextColor = Colors.White, AutomationId = "ExerciseDetailTab" + name };
                tabButton.Clicked += (_, _) => { activeTab = name; Render(); };
                var tabContainer = new Grid();
                tabContainer.Add(tabButton);
                if (selectedTab) tabContainer.Add(new BoxView { Color = Color.FromArgb("#FF9C50"), HeightRequest = 3, CornerRadius = 1.5, Margin = new Thickness(8, 0, 8, 1), VerticalOptions = LayoutOptions.End, InputTransparent = true });
                strip.Add(tabContainer, i);
            }
            body.Children.Add(new Border { BackgroundColor = Surface, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Content = strip });

            if (activeTab == "Info")
            {
                body.Children.Add(DetailCard(Text(exercise, 20, true), Text($"{entry?.EquipmentLabel ?? Equipment(exercise)} · {entry?.MuscleLabel ?? Group(exercise)}", 13, color: Muted)));
                body.Children.Add(DetailCard(Text("Primary muscles", 18, true), Text(entry?.PrimaryMuscles.Count > 0 ? string.Join(", ", entry.PrimaryMuscles.Select(m => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(m))) : Group(exercise), 14, color: Muted)));
                body.Children.Add(DetailCard(Text("Equipment", 18, true), Text(entry?.EquipmentLabel ?? Equipment(exercise), 14, color: Muted)));
                var instructions = entry?.Instructions.Count > 0 ? string.Join("\n\n", entry.Instructions.Select((step, index) => $"{index + 1}   {step}")) : exercise == "Bench Press"
                    ? "1   Lie on a flat bench with your feet on the floor.\n\n2   Grip the bar slightly wider than shoulder-width.\n\n3   Lower the bar to your chest with control.\n\n4   Press the bar up until your arms are extended."
                    : "Instructions for this exercise are not available yet.";
                body.Children.Add(DetailCard(Text("Instructions", 18, true), Text(instructions, 13, color: Muted)));
            }
            else if (activeTab == "History")
            {
                body.Children.Add(Text("Workout History", 20, true));
                if (sessions.Count == 0) body.Children.Add(DetailCard(Text("No workouts recorded for this exercise yet.", 13, color: Muted)));
                foreach (var session in sessions)
                {
                    var relevant = session.Sets.Where(set => set.Exercise == exercise).ToList();
                    var best = relevant.OrderByDescending(set => set.Weight).ThenByDescending(set => set.Reps).First();
                    body.Children.Add(DetailCard(Text(session.Finished.ToString("ddd, MMM d, yyyy"), 15, true), Text($"{relevant.Count} {(relevant.Count == 1 ? "set" : "sets")} · {best.Weight:g} kg × {best.Reps}", 13, color: Muted)));
                }
            }
            else if (activeTab == "Statistics")
            {
                body.Children.Add(Text("Progress", 20, true));
                if (allSets.Count == 0) body.Children.Add(DetailCard(Text("Complete a workout with this exercise to see your progress.", 13, color: Muted)));
                else
                {
                    var chronological = sessions.OrderBy(session => session.Finished).Select(session => session.Sets.Where(set => set.Exercise == exercise).Max(set => set.Weight)).ToArray();
                    body.Children.Add(DetailCard(Text("Max weight · all time", 13, color: Muted), Text($"{allSets.Max(set => set.Weight):N1} kg", 23, true), new ExerciseProgressChart { Values = chronological, HeightRequest = 140 }));
                    body.Children.Add(DetailCard(Text("Volume", 18, true), Text("Total · all time", 13, color: Muted), Text($"{allSets.Sum(set => set.Weight * set.Reps):N0} kg", 23, true)));
                    var averages = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 10 };
                    averages.Add(DetailCard(Text("Avg. weight", 12, color: Muted), Text($"{allSets.Average(set => set.Weight):N1} kg", 17, true)));
                    averages.Add(DetailCard(Text("Avg. reps", 12, color: Muted), Text($"{allSets.Average(set => set.Reps):N1}", 17, true)), 1);
                    body.Children.Add(averages);
                }
            }
            else
            {
                body.Children.Add(Text("Personal Records", 20, true));
                if (allSets.Count == 0) body.Children.Add(DetailCard(Text("Your records will appear after you complete a workout with this exercise.", 13, color: Muted)));
                else
                {
                    var heaviest = allSets.OrderByDescending(set => set.Weight).ThenByDescending(set => set.Reps).First();
                    var mostReps = allSets.OrderByDescending(set => set.Reps).ThenByDescending(set => set.Weight).First();
                    var bestVolume = sessions.Max(session => session.Sets.Where(set => set.Exercise == exercise).Sum(set => set.Weight * set.Reps));
                    body.Children.Add(DetailCard(Text("Heaviest weight", 13, color: Muted), Text($"{heaviest.Weight:g} kg × {heaviest.Reps}", 20, true)));
                    body.Children.Add(DetailCard(Text("Most reps", 13, color: Muted), Text($"{mostReps.Weight:g} kg × {mostReps.Reps}", 20, true)));
                    body.Children.Add(DetailCard(Text("Best volume (workout)", 13, color: Muted), Text($"{bestVolume:N0} kg", 20, true)));
                }
            }
        }
        Render();
    }

    sealed class ExerciseProgressChart : GraphicsView, IDrawable
    {
        public double[] Values { get; init; } = [];
        public ExerciseProgressChart() { Drawable = this; InputTransparent = true; }
        public void Draw(ICanvas canvas, RectF bounds)
        {
            if (Values.Length == 0) return;
            var left = 8f; var right = bounds.Width - 8f; var top = 12f; var bottom = bounds.Height - 12f;
            canvas.StrokeColor = Color.FromArgb("#414654"); canvas.StrokeSize = 1;
            for (var i = 0; i < 4; i++) { var y = top + (bottom - top) * i / 3; canvas.DrawLine(left, y, right, y); }
            var min = Math.Min(0, Values.Min()); var max = Math.Max(min + 1, Values.Max());
            float X(int i) => Values.Length == 1 ? (left + right) / 2 : left + (right - left) * i / (Values.Length - 1);
            float Y(double value) => bottom - (float)((value - min) / (max - min)) * (bottom - top);
            canvas.StrokeColor = Accent; canvas.StrokeSize = 3; canvas.FillColor = Accent;
            for (var i = 0; i < Values.Length; i++)
            {
                if (i > 0) canvas.DrawLine(X(i - 1), Y(Values[i - 1]), X(i), Y(Values[i]));
                canvas.FillCircle(X(i), Y(Values[i]), 4);
            }
        }
    }
    void StartEmptyWorkout()
    {
        if (workoutInProgress) { LogWorkout(); return; }
        standaloneWorkout = true;
        StartWorkoutCore(new Workout { Name = "Workout" });
    }
    void StartWorkout(Workout workout)
    {
        if (workoutInProgress) { LogWorkout(); return; }
        standaloneWorkout = false;
        StartWorkoutCore(workout);
    }
    void StartWorkoutCore(Workout workout)
    {
        selected = workout;
        workoutInProgress = true;
        sets.Clear();
        pendingExercises.Clear();
        activeExercises.Clear();
        activeExercises.AddRange(workout.Exercises.Select(name => new WorkoutExercise(name)));
        started = DateTime.Now;
        StopWorkoutTimers();
        workoutClock = Dispatcher.CreateTimer();
        workoutClock.Interval = TimeSpan.FromSeconds(1);
        workoutClock.Tick += (_, _) => { if (elapsedLabel != null) elapsedLabel.Text = FormatElapsed(); };
        workoutClock.Start();
        LogWorkout();
    }
    async void DiscardWorkout()
    {
        if (selected == null || !await AlertAsync("Discard workout?", "Your logged sets will be lost.", "Discard", "Keep training")) return;
        var workout = selected;
        workoutInProgress = false;
        selected = null;
        StopWorkoutTimers();
        sets.Clear();
        activeExercises.Clear();
        pendingExercises.Clear();
        if (standaloneWorkout) Workouts();
        else WorkoutDetail(workout);
    }
    string FormatElapsed()
    {
        var elapsed = DateTime.Now - started;
        return elapsed.TotalHours >= 1 ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}" : $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
    }

    void StopWorkoutTimers()
    {
        workoutClock?.Stop(); workoutClock = null; elapsedLabel = null;
        restClock?.Stop(); restClock = null; restingSet = null; restLabel = null; refreshRestSection = null;
    }

    int RestRemaining() => restPaused ? restSeconds : Math.Max(0, (int)Math.Ceiling((restDeadline - DateTime.UtcNow).TotalSeconds));
    static string FormatRest(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    void FinishInlineRest(WorkoutSetDraft draft)
    {
        if (restingSet != draft) return;
        restClock?.Stop(); draft.RestFinished = true; restingSet = null; restLabel = null;
        var redraw = refreshRestSection; refreshRestSection = null; redraw?.Invoke();
    }

    void StartInlineRest(WorkoutSetDraft draft, Action refresh)
    {
        restClock?.Stop();
        var previousRefresh = refreshRestSection;
        if (restingSet != null) restingSet.RestFinished = true;
        restingSet = null; restLabel = null; refreshRestSection = null;
        if (previousRefresh != refresh) previousRefresh?.Invoke();
        draft.RestFinished = false;
        restingSet = draft; refreshRestSection = refresh; restSeconds = 90; restPaused = false;
        restDeadline = DateTime.UtcNow.AddSeconds(restSeconds);
        restClock = Dispatcher.CreateTimer(); restClock.Interval = TimeSpan.FromSeconds(1);
        restClock.Tick += (_, _) =>
        {
            var remaining = RestRemaining();
            if (restLabel != null) restLabel.Text = FormatRest(remaining);
            if (remaining == 0) FinishInlineRest(draft);
        };
        restClock.Start();
        refresh();
    }

    void LogWorkout()
    {
        if (selected == null) return;
        var workout = selected;
        screenBack = DiscardWorkout;
        root.Children.Clear(); root.RowDefinitions.Clear();
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        var header = new Grid { Padding = new Thickness(16, 10), ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) } };
        var back = new Button { Text = "‹", FontSize = 30, Padding = 0, MinimumHeightRequest = 0, WidthRequest = 40, HeightRequest = 48, BackgroundColor = Colors.Transparent, TextColor = Colors.White, AutomationId = "WorkoutBack" };
        back.Clicked += (_, _) => DiscardWorkout(); header.Add(back);
        var title = Text(workout.Name, 18, true); title.LineBreakMode = LineBreakMode.TailTruncation;
        header.Add(Stack(title, Text($"{activeExercises.Count} {(activeExercises.Count == 1 ? "exercise" : "exercises")}", 12, color: Muted)), 1);
        elapsedLabel = Text(FormatElapsed(), 14, true, Accent);
        header.Add(new Border { BackgroundColor = AccentSurface, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = new Thickness(10, 8), Content = elapsedLabel, VerticalOptions = LayoutOptions.Center }, 2);
        var options = new Button { Text = "⋮", FontSize = 23, WidthRequest = 36, HeightRequest = 48, MinimumHeightRequest = 0, Padding = 0, BackgroundColor = Colors.Transparent, TextColor = Colors.White, AutomationId = "WorkoutOptions" };
        options.Clicked += async (_, _) => { if (await ActionSheetAsync("Workout", "Cancel", null, "Discard workout") == "Discard workout") DiscardWorkout(); };
        header.Add(options, 3); root.Add(header);

        body = new VerticalStackLayout { Spacing = 18, Padding = new Thickness(16, 14, 16, 24), VerticalOptions = LayoutOptions.Start };
        var scroll = new ScrollView { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
        root.Add(scroll, 0, 1);
        AnimateIn(body);
        if (activeExercises.Count == 0) body.Children.Add(Card(Text("No exercises yet. Add exercises to start logging sets.", 13, color: Muted)));
        foreach (var occurrence in activeExercises)
        {
            var exercise = occurrence.Name;
            var exerciseSets = occurrence.Drafts;
            var section = new VerticalStackLayout { Spacing = 10 };
            var entry = catalogInitialization?.IsCompletedSuccessfully == true ? catalog.FindByName(exercise) : null;
            var previousSession = data.Sessions.OrderByDescending(session => session.Finished).FirstOrDefault(session => session.Sets.Any(set => set.Exercise == exercise));
            var previousSets = previousSession?.Sets.Where(set => set.Exercise == exercise).ToList() ?? [];

            void DrawSection()
            {
                section.Children.Clear();
                var image = new Border { BackgroundColor = Raised, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, WidthRequest = 62, HeightRequest = 62, Content = ExerciseImage(entry, 50, ExerciseSymbol(exercise)) };
                var exerciseName = Text(exercise, 17, true); exerciseName.LineBreakMode = LineBreakMode.WordWrap;
                var count = Text($"{exerciseSets.Count} {(exerciseSets.Count == 1 ? "set" : "sets")}  ·  1:30 rest", 12, color: Muted);
                var heading = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 10 };
                heading.Add(image); heading.Add(Stack(exerciseName, count), 1);
                var more = new Button { Text = "⋯", FontSize = 22, WidthRequest = 38, HeightRequest = 48, MinimumHeightRequest = 0, Padding = 0, BackgroundColor = Colors.Transparent, TextColor = Colors.White, AutomationId = "WorkoutExerciseOptions" + exercise.Replace(" ", "") };
                more.Clicked += async (_, _) =>
                {
                    if (await ActionSheetAsync(exercise, "Cancel", null, "Remove exercise") != "Remove exercise") return;
                    if (exerciseSets.Any(d => d.Completed != null) && !await AlertAsync("Remove exercise?", "Its logged sets will be removed from this workout.", "Remove", "Cancel")) return;
                    foreach (var draft in exerciseSets) if (draft.Completed != null) sets.Remove(draft.Completed);
                    if (restingSet != null && exerciseSets.Contains(restingSet)) { restClock?.Stop(); restingSet = null; restLabel = null; refreshRestSection = null; }
                    activeExercises.Remove(occurrence); LogWorkout();
                };
                heading.Add(more, 2); section.Children.Add(heading);

                Grid SetColumns() => new() { ColumnDefinitions = { new ColumnDefinition(34), new ColumnDefinition(GridLength.Star), new ColumnDefinition(62), new ColumnDefinition(56), new ColumnDefinition(42) }, ColumnSpacing = 4 };
                var labels = SetColumns();
                string[] headings = ["SET", "PREVIOUS", "KG", "REPS", "✓"];
                for (var column = 0; column < headings.Length; column++)
                {
                    var label = Text(headings[column], 10, true, column == 1 ? Muted : Colors.White);
                    label.HorizontalTextAlignment = column == 1 ? TextAlignment.Start : TextAlignment.Center;
                    label.VerticalTextAlignment = TextAlignment.Center; labels.Add(label, column);
                }
                section.Children.Add(labels);

                var setFields = new List<(Entry Weight, Entry Reps)>();
                for (var i = 0; i < exerciseSets.Count; i++)
                {
                    var index = i; var draft = exerciseSets[i]; var completed = draft.Completed != null;
                    var row = SetColumns();
                    var number = Text((i + 1).ToString(), 14, true); number.HorizontalTextAlignment = TextAlignment.Center; number.VerticalTextAlignment = TextAlignment.Center; row.Add(number);
                    var previous = i < previousSets.Count ? $"{previousSets[i].Weight:g} kg × {previousSets[i].Reps}" : "—";
                    var previousLabel = Text(previous, 11, color: Muted); previousLabel.VerticalTextAlignment = TextAlignment.Center; previousLabel.LineBreakMode = LineBreakMode.TailTruncation; row.Add(previousLabel, 1);
                    Entry NumericInput(string value, string id)
                    {
                        var isWeight = id == "WorkoutSetWeight";
                        var field = new Entry { Text = value, Placeholder = "—", PlaceholderColor = Muted, TextColor = Colors.White, FontFamily = "ManropeSemiBold", FontSize = 14, Keyboard = Keyboard.Numeric, HorizontalTextAlignment = TextAlignment.Center, BackgroundColor = Colors.Transparent, IsEnabled = !completed, AutomationId = id };
                        SemanticProperties.SetDescription(field, (isWeight ? "Weight in kilograms" : "Repetitions") + $", set {index + 1}, {exercise}");
                        var seedAllSets = false;
                        string SetValue(WorkoutSetDraft set) => isWeight ? set.Weight : set.Reps;
                        field.Unfocused += (_, _) => seedAllSets = false;
                        field.TextChanged += (_, e) =>
                        {
                            var updated = e.NewTextValue ?? "";
                            if (draft.Completed != null || SetValue(draft) == updated) return;
                            // Keep seeding until focus leaves so every digit of the first entry is copied.
                            seedAllSets |= updated.Length > 0 && exerciseSets.All(set => SetValue(set).Length == 0);
                            for (var target = seedAllSets ? 0 : index; target < setFields.Count; target++)
                            {
                                var set = exerciseSets[target];
                                if (set.Completed != null) continue;
                                if (isWeight) set.Weight = updated;
                                else set.Reps = updated;
                                if (target != index)
                                {
                                    var fields = setFields[target];
                                    (isWeight ? fields.Weight : fields.Reps).Text = updated;
                                }
                            }
                        };
                        return field;
                    }
                    Border InputBox(Entry field) => new() { BackgroundColor = Color.FromArgb("#2B3039"), Stroke = new SolidColorBrush(Color.FromArgb("#414654")), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 8 }, HeightRequest = 42, Content = field };
                    var weight = NumericInput(draft.Weight, "WorkoutSetWeight"); row.Add(InputBox(weight), 2);
                    var reps = NumericInput(draft.Reps, "WorkoutSetReps"); row.Add(InputBox(reps), 3);
                    setFields.Add((weight, reps));
                    var check = new Button { Text = completed ? "✓" : "□", FontSize = 20, Padding = 0, HeightRequest = 42, WidthRequest = 42, MinimumHeightRequest = 0, CornerRadius = 8, BackgroundColor = completed ? Color.FromArgb("#2E8E4D") : Raised, TextColor = Colors.White, AutomationId = $"CompleteSet{index + 1}" };
                    SemanticProperties.SetDescription(check, (completed ? "Undo completed " : "Complete ") + $"set {index + 1}, {exercise}");
                    check.Clicked += async (_, _) =>
                    {
                        if (draft.Completed != null)
                        {
                            sets.Remove(draft.Completed); draft.Completed = null; draft.RestFinished = false;
                            if (restingSet == draft) { restClock?.Stop(); restingSet = null; restLabel = null; refreshRestSection = null; }
                            DrawSection(); return;
                        }
                        if (!double.TryParse(draft.Weight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var kg) || !double.IsFinite(kg) || kg < 0 || !int.TryParse(draft.Reps, out var repetitions) || repetitions <= 0)
                        {
                            await AlertAsync("Check this set", "Enter a valid weight and a positive number of reps.", "OK"); return;
                        }
                        draft.Completed = new LoggedSet { Exercise = exercise, Weight = kg, Reps = repetitions }; sets.Add(draft.Completed);
                        var currentIndex = exerciseSets.IndexOf(draft);
                        if (currentIndex > 0) exerciseSets[currentIndex - 1].RestFinished = true;
                        StartInlineRest(draft, DrawSection);
                    };
                    row.Add(check, 4);
                    void DeleteSet()
                    {
                        if (draft.Completed != null) sets.Remove(draft.Completed);
                        if (restingSet == draft) { restClock?.Stop(); restingSet = null; restLabel = null; refreshRestSection = null; }
                        exerciseSets.Remove(draft);
                        DrawSection();
                    }
                    SwipeItems DeleteAction()
                    {
                        var icon = new Microsoft.Maui.Controls.Shapes.Path { Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString("M 3,5 L 17,5 M 7,5 L 7,3 L 13,3 L 13,5 M 5,5 L 6,17 L 14,17 L 15,5 M 8,8 L 8,14 M 12,8 L 12,14")!, Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 1.6, WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center };
                        var caption = Text("Delete", 13, true); caption.VerticalTextAlignment = TextAlignment.Center;
                        var contents = new HorizontalStackLayout { Spacing = 6, Padding = new Thickness(8, 0), VerticalOptions = LayoutOptions.Center };
                        contents.Children.Add(icon); contents.Children.Add(caption);
                        var background = new Border { BackgroundColor = Color.FromArgb("#B3261E"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Margin = new Thickness(0, 1), Content = contents };
                        var item = new SwipeItemView { BackgroundColor = Colors.Transparent, WidthRequest = 110, Content = background };
                        item.Invoked += (_, _) => DeleteSet();
                        var actions = new SwipeItems { Mode = SwipeMode.Execute };
                        actions.Add(item);
                        return actions;
                    }
                    var setCard = new Border { BackgroundColor = completed ? CompletedSurface : Surface, Stroke = new SolidColorBrush(completed ? Color.FromArgb("#285340") : Color.FromArgb("#343A4B")), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Padding = new Thickness(5, 4), Content = row };
                    section.Children.Add(new SwipeView { Content = setCard, LeftItems = DeleteAction() });
                    if (restingSet == draft)
                    {
                        refreshRestSection = DrawSection;
                        const int restHeight = 28;
                        var countdown = Text(FormatRest(RestRemaining()), 16, true, Accent); countdown.VerticalTextAlignment = TextAlignment.Center; restLabel = countdown;
                        var rest = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(54), new ColumnDefinition(48), new ColumnDefinition(48) }, ColumnSpacing = 4 };
                        var hint = restPaused ? "Paused" : index + 1 < exerciseSets.Count ? $"Next: set {index + 2}" : "Resting…";
                        var details = Text(hint, 11, color: Muted);
                        details.VerticalTextAlignment = TextAlignment.Center;
                        details.LineBreakMode = LineBreakMode.TailTruncation;
                        rest.Add(countdown);
                        rest.Add(details, 1);
                        var extra = new Button { Text = "+30s", FontSize = 12, Padding = 0, HeightRequest = restHeight, MinimumHeightRequest = 0, BackgroundColor = Raised, TextColor = Colors.White, AutomationId = "RestAdd30" };
                        SemanticProperties.SetDescription(extra, "Add 30 seconds to rest");
                        extra.Clicked += (_, _) => { restSeconds = RestRemaining() + 30; if (!restPaused) restDeadline = DateTime.UtcNow.AddSeconds(restSeconds); if (restLabel != null) restLabel.Text = FormatRest(restSeconds); }; rest.Add(extra, 2);
                        var pause = new Button { Text = restPaused ? "▶" : "Ⅱ", FontSize = 15, Padding = 0, HeightRequest = restHeight, MinimumHeightRequest = 0, BackgroundColor = Raised, TextColor = Colors.White, AutomationId = "RestPause" };
                        SemanticProperties.SetDescription(pause, restPaused ? "Resume rest timer" : "Pause rest timer");
                        pause.Clicked += (_, _) => { if (!restPaused) { restSeconds = RestRemaining(); restPaused = true; restClock?.Stop(); } else { restPaused = false; restDeadline = DateTime.UtcNow.AddSeconds(restSeconds); restClock?.Start(); } DrawSection(); }; rest.Add(pause, 3);
                        var finishRest = new Button { Text = "✓", FontSize = 16, Padding = 0, HeightRequest = restHeight, MinimumHeightRequest = 0, BackgroundColor = CompletedSurface, TextColor = RestCompleteColor, AutomationId = "RestFinish" };
                        SemanticProperties.SetDescription(finishRest, "Finish rest timer");
                        finishRest.Clicked += (_, _) => FinishInlineRest(draft);
                        rest.Add(finishRest, 4);
                        section.Children.Add(new Border { BackgroundColor = Color.FromArgb("#30261F"), Stroke = new SolidColorBrush(Accent), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(8, 0), Content = rest });
                    }
                    else if (draft.RestFinished)
                    {
                        void RestartRest()
                        {
                            if (draft.RestFinished) StartInlineRest(draft, DrawSection);
                        }
                        var status = Text("0:00  ·  Rest complete", 12, true, RestCompleteColor);
                        status.VerticalTextAlignment = TextAlignment.Center;
                        var restart = Button("Restart", RestartRest);
                        restart.FontSize = 12;
                        restart.BackgroundColor = CompletedSurface;
                        restart.BorderWidth = 0;
                        restart.TextColor = RestCompleteColor;
                        SemanticProperties.SetDescription(restart, $"Restart rest timer for set {index + 1}");
                        var finished = new Border
                        {
                            BackgroundColor = CompletedSurface, Stroke = new SolidColorBrush(Color.FromArgb("#285340")),
                            StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 10 },
                            Padding = new Thickness(10, 0), Content = Row(status, restart)
                        };
                        RestRestartGesture.Attach(status, RestartRest);
                        section.Children.Add(finished);
                    }
                    else
                    {
                        section.Children.Add(new Border { BackgroundColor = Color.FromArgb("#30261F"), Stroke = new SolidColorBrush(Color.FromArgb("#713100")), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(10, 3), Content = Text("1:30  ·  Rest timer", 11, color: Accent) });
                    }
                }
                var addSet = Button("＋  Add set (1:30 rest)", () =>
                {
                    var previous = exerciseSets.LastOrDefault();
                    exerciseSets.Add(new WorkoutSetDraft
                    {
                        Weight = previous?.Weight ?? "",
                        Reps = previous?.Reps ?? ""
                    });
                    DrawSection();
                });
                addSet.TextColor = Accent; addSet.BackgroundColor = Color.FromArgb("#30261F"); addSet.BorderColor = Accent; addSet.BorderWidth = 1; addSet.AutomationId = "AddSet" + exercise.Replace(" ", "");
                section.Children.Add(addSet);
                if (previousSets.Count > 0)
                {
                    var last = previousSets.OrderByDescending(set => set.Weight).ThenByDescending(set => set.Reps).First();
                    section.Children.Add(Card(Stack(Text("Last time", 13, true), Text($"{previousSets.Count} sets · {last.Weight:g} kg × {last.Reps} reps", 12, color: Muted))));
                }
            }
            DrawSection();
            var exerciseCard = Card(section);
            exerciseCard.Padding = 10;
            body.Children.Add(exerciseCard);
        }
        var addExercises = Button("＋ Add exercises", () => { pendingExercises.Clear(); Exercises(selectingForSession: true); });
        addExercises.AutomationId = "AddWorkoutExercises";
        body.Children.Add(addExercises);
        var finish = Button("⚑  Finish Workout", async () =>
        {
            if (sets.Count == 0) { await AlertAsync("No sets logged", "Complete a set before finishing.", "OK"); return; }
            data.Sessions.Add(new Session { Name = workout.Name, Finished = DateTime.Now, DurationMinutes = Math.Max(1, (int)(DateTime.Now - started).TotalMinutes), Sets = sets.ToList() });
            Save(); StopWorkoutTimers(); sets.Clear(); activeExercises.Clear(); pendingExercises.Clear(); selected = null; workoutInProgress = false; ShowTab("Home");
        }, true);
        finish.AutomationId = "FinishWorkout";
        root.Add(new Border { StrokeThickness = 0, Padding = new Thickness(16, 10), Content = finish }, 0, 2);
        root.Add(NavigationBar("Workout"), 0, 3);
    }
    void History()
    {
        Page("History", true, () => ShowTab(tab));
        if (data.Sessions.Count == 0) body.Children.Add(Card(Text("Completed workouts will appear here.", 14, color: Muted)));
        foreach (var session in data.Sessions.OrderByDescending(s => s.Finished)) { var s = session; body.Children.Add(Card(Row(Stack(Text(s.Finished.ToString("ddd, MMM d"), 14, true), Text($"{s.Name} · {s.Sets.Count} sets", 12, color: Muted)), Button($"{s.DurationMinutes} min  ›", () => SessionDetail(s))))); }
    }
    void SessionDetail(Session session) { Page(session.Name, true, History); body.Children.Add(Text(session.Finished.ToString("f"), 13, color: Muted)); foreach (var group in session.Sets.GroupBy(s => s.Exercise)) body.Children.Add(Card(Stack(Text(group.Key, 16, true), Text(string.Join("\n", group.Select(s => $"{s.Weight:g} kg × {s.Reps}")), 14, color: Muted)))); }
    void Progress()
    {
        Page("Progress");
        var volume = data.Sessions.SelectMany(s => s.Sets).Sum(s => s.Weight * s.Reps);
        body.Children.Add(FeatureCard(Stack(Text("Total volume", 14, true, Accent), Text($"{volume:N0} kg", 32, true), Text("All time", 13, color: Muted))));
        body.Children.Add(Text("Your training", 20, true));
        body.Children.Add(Stats(($"{data.Sessions.Count}", "Workouts"), ($"{data.Sessions.Sum(s => s.Sets.Count)}", "Sets completed")));
        body.Children.Add(Button("View history  ›", History));
    }
    void Social() { Page("Social", true, () => ShowTab("Home")); body.Children.Add(Card(Stack(Text("Train together", 18, true), Text("Social features need an online service. Your workouts currently stay on this device.", 14, color: Muted)))); }
    void Profile()
    {
        Page("Profile");
        body.Children.Add(FeatureCard(Stack(Text(data.Name, 26, true))));
        body.Children.Add(Stats(($"{data.Sessions.Count}", "Workouts"), ($"{data.Sessions.Sum(s => s.DurationMinutes)} min", "Total time")));
        body.Children.Add(Button("Edit name  ›", async () => { var name = await PromptAsync("Your name", "Name", "Save", "Cancel", initialValue: data.Name, maxLength: 60); if (!string.IsNullOrWhiteSpace(name)) { data.Name = name.Trim(); Save(); Profile(); } }));
        body.Children.Add(Button($"Weekly goal: {data.Goal} workouts  ›", async () => { var value = await PromptAsync("Weekly goal", "Workouts per week (1–7)", "Save", "Cancel", keyboard: Keyboard.Numeric); if (int.TryParse(value, out var goal) && goal is >= 1 and <= 7) { data.Goal = goal; Save(); Profile(); } }));
        body.Children.Add(Button("History  ›", History));
    }
    public sealed class TrainingData { public bool Onboarded { get; set; } public string Name { get; set; } = "Athlete"; public int Goal { get; set; } = 4; public List<string> Favorites { get; set; } = []; public List<Workout> Workouts { get; set; } = []; public List<Session> Sessions { get; set; } = []; }
    public sealed class Workout { public string Name { get; set; } = ""; public List<string> Exercises { get; set; } = []; }
    public sealed class Session { public string Name { get; set; } = ""; public DateTime Finished { get; set; } public int DurationMinutes { get; set; } public List<LoggedSet> Sets { get; set; } = []; }
    public sealed class LoggedSet { public string Exercise { get; set; } = ""; public double Weight { get; set; } public int Reps { get; set; } }
}

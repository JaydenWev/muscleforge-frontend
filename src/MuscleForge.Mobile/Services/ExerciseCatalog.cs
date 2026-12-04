using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Android.Database.Sqlite;

namespace MuscleForge.Mobile.Services;

// The source JSON is read only while creating the catalog. All subsequent reads use SQLite.
public sealed class ExerciseCatalog
{
    public const string SourceRevision = "f00c92c7dcf1216a928a52c3706c7ce8e2f71ed5";
    const string SeedVersion = "1";
    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    static readonly string DatabasePath = Path.Combine(FileSystem.AppDataDirectory, "exercises.db3");

    static SQLiteDatabase Open() => SQLiteDatabase.OpenOrCreateDatabase(DatabasePath, null)!;

    public async Task InitializeAsync()
    {
        using var db = Open();
        db.ExecSQL("CREATE TABLE IF NOT EXISTS catalog_metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL)");
        db.ExecSQL("CREATE TABLE IF NOT EXISTS exercises (id TEXT PRIMARY KEY, name TEXT NOT NULL UNIQUE, muscle_group TEXT NOT NULL, data TEXT NOT NULL)");
        db.ExecSQL("CREATE INDEX IF NOT EXISTS ix_exercise_name ON exercises(name COLLATE NOCASE)");
        using (var marker = db.RawQuery("SELECT value FROM catalog_metadata WHERE key = 'seed_version'", null))
            if (marker != null && marker.MoveToFirst() && marker.GetString(0) == SeedVersion) return;

        await using var stream = await FileSystem.OpenAppPackageFileAsync("exercises.json");
        var exercises = await JsonSerializer.DeserializeAsync<List<Exercise>>(stream, JsonOptions)
            ?? throw new InvalidDataException("The bundled exercise catalog is empty.");
        if (exercises.Count == 0 || exercises.Any(item => string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name)))
            throw new InvalidDataException("The bundled exercise catalog contains invalid entries.");
        if (exercises.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != exercises.Count || exercises.Select(item => item.Name).Distinct(StringComparer.Ordinal).Count() != exercises.Count)
            throw new InvalidDataException("The bundled exercise catalog contains duplicate IDs or names.");

        db.BeginTransaction();
        try
        {
            // Replace only catalog records, not any future user-data tables.
            db.ExecSQL("DELETE FROM exercises");
            using var insert = db.CompileStatement("INSERT INTO exercises(id, name, muscle_group, data) VALUES (?, ?, ?, ?)")!;
            void Add(Exercise exercise)
            {
                insert.ClearBindings();
                insert.BindString(1, exercise.Id);
                insert.BindString(2, exercise.Name);
                insert.BindString(3, exercise.FilterGroup);
                insert.BindString(4, JsonSerializer.Serialize(exercise));
                insert.ExecuteInsert();
            }
            foreach (var exercise in exercises) Add(exercise);
            db.ExecSQL("INSERT OR REPLACE INTO catalog_metadata(key, value) VALUES ('seed_version', '" + SeedVersion + "')");
            db.SetTransactionSuccessful();
        }
        finally { db.EndTransaction(); }
    }

    static string Where(string filter) => filter == "All" ? "instr(lower(name), lower(?)) > 0" : "instr(lower(name), lower(?)) > 0 AND muscle_group = ?";
    static string[] Parameters(string search, string filter) => filter == "All" ? [search] : [search, filter];

    public int Count(string search = "", string filter = "All")
    {
        using var db = Open();
        using var cursor = db.RawQuery("SELECT count(*) FROM exercises WHERE " + Where(filter), Parameters(search, filter))!;
        return cursor.MoveToFirst() ? cursor.GetInt(0) : 0;
    }

    public List<Exercise> FindPage(string search, string filter, int limit, int offset = 0)
    {
        using var db = Open();
        using var cursor = db.RawQuery("SELECT data FROM exercises WHERE " + Where(filter) + " ORDER BY name COLLATE NOCASE, id LIMIT ? OFFSET ?", [.. Parameters(search, filter), limit.ToString(CultureInfo.InvariantCulture), offset.ToString(CultureInfo.InvariantCulture)])!;
        var result = new List<Exercise>();
        while (cursor.MoveToNext()) result.Add(JsonSerializer.Deserialize<Exercise>(cursor.GetString(0)!, JsonOptions)!);
        return result;
    }

    public Exercise? FindByName(string name)
    {
        using var db = Open();
        using var cursor = db.RawQuery("SELECT data FROM exercises WHERE name = ?", [name])!;
        return cursor.MoveToFirst() ? JsonSerializer.Deserialize<Exercise>(cursor.GetString(0)!, JsonOptions) : null;
    }


}

public sealed class Exercise
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Force { get; set; }
    public string? Level { get; set; }
    public string? Mechanic { get; set; }
    public string? Equipment { get; set; }
    public List<string> PrimaryMuscles { get; set; } = [];
    public List<string> SecondaryMuscles { get; set; } = [];
    public List<string> Instructions { get; set; } = [];
    public string? Category { get; set; }
    public List<string> Images { get; set; } = [];
    [JsonIgnore]
    public string FilterGroup => (PrimaryMuscles.FirstOrDefault() ?? "").ToLowerInvariant() switch
    {
        "chest" => "Chest", "lats" or "middle back" or "lower back" or "traps" => "Back",
        "shoulders" => "Shoulders", "biceps" or "triceps" or "forearms" => "Arms",
        "quadriceps" or "hamstrings" or "calves" or "glutes" or "adductors" or "abductors" => "Legs",
        _ => "Other"
    };
    [JsonIgnore]
    public string MuscleLabel => Title(PrimaryMuscles.FirstOrDefault() ?? "Other");
    [JsonIgnore]
    public string EquipmentLabel => Equipment switch { null => "Not specified", "body only" => "Bodyweight", _ => Title(Equipment) };
    [JsonIgnore]
    public string? ImageUrl => Images.Count == 0 ? null : "https://raw.githubusercontent.com/yuhonas/free-exercise-db/" + ExerciseCatalog.SourceRevision + "/exercises/" + string.Join("/", Images[0].Split('/').Select(Uri.EscapeDataString));
    static string Title(string value) => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value.Replace('_', ' '));
}

// Зеркало контракта livery-ui/src/bridge/types.ts. Имена полей в JSON — camelCase (см. Json.Options).
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveryCatalog.Core.Contract;

// Enum со строками в camelCase: Livery → "livery", AircraftMod → "aircraftMod"
public sealed class CamelEnumConverter : JsonStringEnumConverter
{
    public CamelEnumConverter() : base(JsonNamingPolicy.CamelCase) { }
}

[JsonConverter(typeof(JsonStringEnumConverter))] // "MSFS2020" / "MSFS2024" как есть
public enum Sim { MSFS2020, MSFS2024 }

[JsonConverter(typeof(CamelEnumConverter))]
public enum CardCategory { Livery, AircraftMod, Aircraft, Utility, Other }

[JsonConverter(typeof(CamelEnumConverter))]
public enum SortKey { Popular, Trending, Newest, Updated, Downloads, Rating, Liked }

public record AddonCard(
    string Id,
    string Slug,
    string Title,
    string Author,
    string ThumbnailUrl,
    Sim[] Sims,
    CardCategory Category,
    string Aircraft,
    long Downloads,
    double Rating,
    int RatingCount,
    long SizeBytes,
    string Version,
    bool IsPremium,
    bool IsNew,
    string UpdatedAt);

public sealed record GalleryImage(string Url, string ThumbUrl);
public sealed record VersionEntry(string Version, string Date, string Changelog);

// В JSON подробности лежат плоско: поля карточки и свои (как `AddonDetails extends AddonCard` в TS)
public sealed record AddonDetails : AddonCard
{
    public AddonDetails(AddonCard card) : base(card) { }

    public required GalleryImage[] Images { get; init; }
    public required string DescriptionHtml { get; init; }
    public required long LikeCount { get; init; }
    public required int CommentCount { get; init; }
    public required bool CommentsDisabled { get; init; }
    public required bool DownloadsDisabled { get; init; }
    public required Dictionary<string, int> Ratings { get; init; } // ключи "1".."5"
    public required VersionEntry[] Versions { get; init; }
    public required string[] Tags { get; init; }
    public required string? Airline { get; init; }
    public required string CreatedAt { get; init; }
    public required string SourceUrl { get; init; }
    /// <summary>Slug самолёта на сайте (значение фильтра «самолёт»); пусто, если аддон не привязан к самолёту.</summary>
    public string AircraftSlug { get; init; } = "";
}

public sealed record Comment(
    string Id,
    string? ParentId,
    string Author,
    string AvatarUrl,
    string Text,
    string Date,
    int? Rating,
    string? Kind,
    int Likes);

public sealed record CommentsSummary(string Text, string Lang, string Date);

public sealed record CommentsPage(Comment[] Items, int Page, int TotalPages, int Total, CommentsSummary? Summary);

public sealed record AddonFile(int Id, string Title, string FileName, long SizeBytes, string Version);

/// <summary>FreeOnly — скрыть платные (Premium) аддоны: параметр сайта free=1.</summary>
public sealed record CatalogQuery(string Search, string Sim, string Category, string Aircraft, SortKey Sort, int Page, int PageSize, bool FreeOnly = false);
public sealed record TrendingQuery(int Days, string Category, int Page, int PageSize);
public sealed record CatalogPage(AddonCard[] Items, int Total, bool HasMore);
/// <summary>Count — сколько у сайта аддонов для этого самолёта; 0, если сайт не сообщил.</summary>
public sealed record FacetItem(string Value, string Label, int Count = 0);
public sealed record CatalogFacets(FacetItem[] Aircraft);

public sealed record DownloadState
{
    public required string Kind { get; init; } // idle, queued, downloading, extracting, installed, updateAvailable, error, waitingSite, saved
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Percent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Speed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Message { get; init; }
    /// <summary>Для saved и installed с «лишними» файлами: папка в Загрузках.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Path { get; init; }

    public static DownloadState Idle => new() { Kind = "idle" };
    public static DownloadState Queued => new() { Kind = "queued" };
    public static DownloadState Downloading(double percent, double speed) => new() { Kind = "downloading", Percent = percent, Speed = speed };
    public static DownloadState Extracting => new() { Kind = "extracting" };
    public static DownloadState Installed => new() { Kind = "installed" };
    /// <summary>Пакет установлен, а остальное из архива (программа, файлы для OC3) лежит в Загрузках.</summary>
    public static DownloadState InstalledWithExtras(string message, string path) => new() { Kind = "installed", Message = message, Path = path };
    /// <summary>Сайт просит проверку: открыто окно flightsim.to, ждём, пока пользователь нажмёт Download.</summary>
    public static DownloadState WaitingSite(string message) => new() { Kind = "waitingSite", Message = message };
    /// <summary>В Community это не ставится, файлы сохранены в Загрузки.</summary>
    public static DownloadState Saved(string message, string path) => new() { Kind = "saved", Message = message, Path = path };
    public static DownloadState UpdateAvailable => new() { Kind = "updateAvailable" };
    public static DownloadState Error(string message) => new() { Kind = "error", Message = message };
}

public sealed record DownloadEntry(AddonCard Card, DownloadState State);

/// <summary>Kind: community — папка в Community; pmdg — ливрея в общем пакете PMDG; downloads — папка в Загрузках приложения.</summary>
public sealed record InstalledPackage(string Folder, string Title, Sim Sim, string? Version, long SizeBytes, string? AddonId, string Kind = "community");

public sealed record AppSettings(string? Community2024, string? Community2020, Sim PreferredSim, long ImageCacheBytes, string DownloadsDir = "");

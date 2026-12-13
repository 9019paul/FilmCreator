using System.Text.Json;
using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services.Serialization;

/// <summary>
/// .filmcreator 파일(JSON, UTF-8) 저장/불러오기.
/// <list type="bullet">
///   <item>저장은 임시 파일에 먼저 쓴 뒤 교체한다. 쓰는 도중 실패해도 기존 프로젝트 파일이 망가지지 않는다.</item>
///   <item>불러오기는 잘못된 항목(중복 Id, 없는 참조 등)을 건너뛰고 경고로 알려 준다.
///         파일 자체를 읽을 수 없을 때만 <see cref="ProjectLoadException"/>을 던진다.</item>
///   <item>원본 미디어 파일이 디스크에 없어도 불러오기는 성공한다(저장된 길이·해상도 정보를 그대로 쓴다).</item>
/// </list>
/// </summary>
public sealed class FilmCreatorProjectSerializer : IProjectSerializer
{
    public const string FormatId = "FilmCreator.Project";
    public const int CurrentFormatVersion = 3;
    public const string Extension = ".filmcreator";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string FileExtension => Extension;
    public static string Serialize(Project project) => JsonSerializer.Serialize(ToDto(project), JsonOptions);
    public static Project Deserialize(string json) => FromDto(JsonSerializer.Deserialize<ProjectFileDto>(json, JsonOptions) ?? throw new ProjectLoadException("빈 프로젝트입니다.")).Project;

    public void Save(Project project, string filePath)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        ProjectFileDto dto = ToDto(project);
        string fullPath = Path.GetFullPath(filePath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string tempPath = fullPath + ".saving";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, dto, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    public ProjectLoadResult Load(string filePath)
    {
        ProjectFileDto? dto;
        try
        {
            using var stream = File.OpenRead(filePath);
            dto = JsonSerializer.Deserialize<ProjectFileDto>(stream, JsonOptions);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ProjectLoadException("프로젝트 파일을 찾을 수 없습니다.", ex);
        }
        catch (JsonException ex)
        {
            throw new ProjectLoadException("프로젝트 파일 내용이 손상되었거나 올바른 형식이 아닙니다.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ProjectLoadException($"프로젝트 파일을 읽을 수 없습니다. ({ex.Message})", ex);
        }

        if (dto is null || !string.Equals(dto.Format, FormatId, StringComparison.Ordinal))
            throw new ProjectLoadException("FilmCreator 프로젝트 파일이 아닙니다.");

        if (dto.FormatVersion < 1)
            throw new ProjectLoadException($"알 수 없는 프로젝트 파일 버전입니다: {dto.FormatVersion}");

        if (dto.FormatVersion > CurrentFormatVersion)
            throw new ProjectLoadException(
                $"더 새로운 FilmCreator에서 만든 프로젝트입니다(파일 버전 {dto.FormatVersion}, 지원 버전 {CurrentFormatVersion}).");

        return FromDto(dto);
    }

    private static ProjectFileDto ToDto(Project project) => new()
    {
        Format = FormatId,
        FormatVersion = CurrentFormatVersion,
        Name = project.Name,
        Settings = project.Settings,
        Titles = project.Titles,
        SavedRanges = project.SavedRanges,
        MediaItems = project.MediaItems.Select(m => (MediaItemDto?)new MediaItemDto
        {
            Id = m.Id,
            FilePath = m.FilePath,
            MediaType = m.MediaType.ToString(),
            Duration = m.Duration,
            Width = m.Width,
            Height = m.Height,
            FrameRate = m.FrameRate,
        }).ToList(),
        Clips = project.Clips.Select(c => (ClipDto?)new ClipDto
        {
            Id = c.Id,
            MediaItemId = c.MediaItemId,
            Duration = c.Duration,
            InTime = c.InTime,
            OutTime = c.OutTime,
            Speed = c.Speed,
            Style = c.Style,
        }).ToList(),
        Tracks = project.Tracks.Select(t => (TrackDto?)new TrackDto
        {
            Kind = t.Kind.ToString(),
            ClipIds = t.ClipIds.ToList(),
        }).ToList(),
    };

    private static ProjectLoadResult FromDto(ProjectFileDto dto)
    {
        var warnings = new List<string>();
        var project = new Project(dto.Name) { Settings = dto.Settings ?? new() };
        project.Titles.AddRange(dto.Titles ?? new());

        foreach (MediaItemDto? m in dto.MediaItems ?? new())
        {
            if (m is null)
                continue;

            if (!Enum.TryParse(m.MediaType, ignoreCase: true, out MediaType type)
                || !Enum.IsDefined(type)
                || type == MediaType.Unknown)
            {
                warnings.Add($"미디어 항목 {m.Id}: 알 수 없는 종류 '{m.MediaType}'라서 건너뛰었습니다.");
                continue;
            }

            try
            {
                project.RestoreMediaItem(new MediaItem(m.Id, m.FilePath ?? string.Empty, type, m.Duration, m.Width, m.Height, m.FrameRate));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                warnings.Add($"미디어 항목 {m.Id}을(를) 건너뛰었습니다: {ex.Message}");
            }
        }

        foreach (ClipDto? c in dto.Clips ?? new())
        {
            if (c is null)
                continue;

            if (project.GetMediaItem(c.MediaItemId) is null)
            {
                warnings.Add($"Clip {c.Id}이(가) 없는 미디어 항목 {c.MediaItemId}을(를) 가리켜 건너뛰었습니다.");
                continue;
            }

            try
            {
                project.RestoreClip(new Clip(c.Id, c.MediaItemId, c.Duration, c.InTime, c.OutTime, c.Speed) { Style = c.Style ?? new() });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                warnings.Add($"Clip {c.Id}을(를) 건너뛰었습니다: {ex.Message}");
            }
        }

        foreach(var range in dto.SavedRanges ?? [])
        {
            if(project.GetMediaItem(range.MediaId)==null || !double.IsFinite(range.In) || !double.IsFinite(range.Out)
                || range.In<0 || range.Out<=range.In || string.IsNullOrWhiteSpace(range.Name))
                warnings.Add("불러올 수 없는 보관 구간을 건너뛰었습니다.");
            else project.SavedRanges.Add(range);
        }
        var seenKinds = new HashSet<TrackKind>();
        foreach (TrackDto? t in dto.Tracks ?? new())
        {
            if (t is null)
                continue;

            if (!Enum.TryParse(t.Kind, ignoreCase: true, out TrackKind kind) || !Enum.IsDefined(kind))
            {
                warnings.Add($"알 수 없는 트랙 '{t.Kind}'을(를) 건너뛰었습니다.");
                continue;
            }

            if (!seenKinds.Add(kind))
            {
                warnings.Add($"{kind} 트랙이 두 번 저장되어 있어 두 번째 것은 건너뛰었습니다.");
                continue;
            }

            Track track = project.GetOrAddTrack(kind);
            foreach (int clipId in t.ClipIds ?? new())
            {
                if (project.GetClip(clipId) is null)
                {
                    warnings.Add($"{kind} 트랙이 없는 Clip {clipId}을(를) 가리켜 그 항목을 건너뛰었습니다.");
                    continue;
                }

                if (project.IsClipPlacedOnAnyTrack(clipId))
                {
                    warnings.Add($"Clip {clipId}이(가) 두 번 배치되어 있어 중복을 건너뛰었습니다.");
                    continue;
                }

                project.AppendClipReference(track, clipId);
            }
        }

        if (!seenKinds.Contains(TrackKind.Main))
            warnings.Add("스토리보드(Main) 정보가 없어 빈 스토리보드로 열었습니다.");

        return new ProjectLoadResult(project, warnings);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
            // 임시 파일 정리 실패는 원래 오류를 가리지 않도록 무시한다.
        }
    }
}

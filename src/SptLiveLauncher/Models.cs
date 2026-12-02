using System.Text.Json.Serialization;

namespace SptLauncher;

/// <summary>SPT 通用响应包装：{ "response": ... }。</summary>
public class SptResponse<T>
{
    public T? Response { get; set; }
}

/// <summary>
/// /launcher/v2/profiles 的响应。
/// 5.0 新增 hideProfiles：服务端在隐身模式下不把账号列表交给启动器，改用用户名登录。
/// 旧版客户端忽略该字段不会崩，但会拿到空列表、误判成"没有账号"。
/// </summary>
public class SptProfilesResponse : SptResponse<List<MiniProfile>>
{
    [JsonPropertyName("hideProfiles")]
    public bool HideProfiles { get; set; }
}

/// <summary>register / wipe 的响应：{ "response": bool, "profiles": [...] }。</summary>
public class SptProfilesChangedResponse
{
    public bool Response { get; set; }
    public List<MiniProfile>? Profiles { get; set; }
}

/// <summary>
/// 迷你档案，与 5.0 服务端 LauncherV2 返回结构对齐。
/// 字段名沿用 SPT 的短名（currlvl/currexp/prevexp/nextlvl），不可重命名。
/// </summary>
public class MiniProfile
{
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("nickname")] public string Nickname { get; set; } = "";
    [JsonPropertyName("side")] public string Side { get; set; } = "";
    [JsonPropertyName("currlvl")] public int CurrentLevel { get; set; }
    [JsonPropertyName("currexp")] public long CurrentExp { get; set; }
    [JsonPropertyName("prevexp")] public long PrevLevelExp { get; set; }
    [JsonPropertyName("nextlvl")] public long NextLevelExp { get; set; }
    [JsonPropertyName("maxlvl")] public int MaxLevel { get; set; }
    [JsonPropertyName("profileId")] public string ProfileId { get; set; } = "";
    [JsonPropertyName("edition")] public string Edition { get; set; } = "";
    [JsonPropertyName("invalidOrUnloadableProfile")] public bool Invalid { get; set; }
    [JsonPropertyName("wipe")] public bool Wipe { get; set; }

    [JsonPropertyName("profileCurrency")] public ProfileCurrency? Currency { get; set; }
    [JsonPropertyName("profileStats")] public ProfileStats? Stats { get; set; }

    [JsonIgnore]
    public string DisplayName =>
        string.IsNullOrWhiteSpace(Nickname) || Nickname == "unknown" ? Username : Nickname;

    [JsonIgnore]
    public string Initial => DisplayName.Length > 0 ? DisplayName[..1].ToUpperInvariant() : "?";

    [JsonIgnore]
    public bool HasCharacter => CurrentLevel > 0 && !string.IsNullOrWhiteSpace(Side) && Side != "unknown";

    [JsonIgnore]
    public string SideLabel => Invalid ? Loc.T("sideBroken")
        : HasCharacter ? Side.ToUpperInvariant()
        : Loc.T("sideNone");

    [JsonIgnore]
    public string Subtitle => HasCharacter
        ? $"{Loc.F("level", CurrentLevel)}  ·  {Side.ToUpperInvariant()}"
        : Loc.T("newCharacter");

    /// <summary>等级进度 0..1，用于界面上那条细进度条；拿不到经验值时返回 0。</summary>
    [JsonIgnore]
    public double LevelProgress
    {
        get
        {
            if (!HasCharacter || NextLevelExp <= PrevLevelExp) return 0;
            var ratio = (double)(CurrentExp - PrevLevelExp) / (NextLevelExp - PrevLevelExp);
            return Math.Clamp(double.IsFinite(ratio) ? ratio : 0, 0, 1);
        }
    }
}

public class ProfileCurrency
{
    [JsonPropertyName("roubles")] public long Roubles { get; set; }
    [JsonPropertyName("euros")] public long Euros { get; set; }
    [JsonPropertyName("dollars")] public long Dollars { get; set; }
    [JsonPropertyName("gp")] public long Gp { get; set; }
}

public class ProfileStats
{
    [JsonPropertyName("overall")] public Dictionary<string, string>? Overall { get; set; }
    [JsonPropertyName("pmc")] public Dictionary<string, string>? Pmc { get; set; }
    [JsonPropertyName("scav")] public Dictionary<string, string>? Scav { get; set; }
}

namespace RadioTray;

internal sealed record AudioEqualizerPreset(string Id, string Name, float Preamp, float[] Gains);

internal static class AudioEqualizerProfiles
{
    public const string ManualId = "manual";

    public static IReadOnlyList<AudioEqualizerPreset> BuiltIn { get; } = new[]
    {
        new AudioEqualizerPreset("original", "Исходное звучание", 0f, new float[10]),
        new AudioEqualizerPreset("bass", "Больше баса", -5f, new[] { 5f, 4f, 3f, 1f, 0f, -1f, -1f, 0f, 1f, 1f }),
        new AudioEqualizerPreset("clear", "Чёткое звучание", -4f, new[] { -2f, -1f, 0f, 2f, 3f, 3f, 2f, 1f, 0f, 0f }),
        new AudioEqualizerPreset("rock", "Рок", -5f, new[] { 4f, 3f, 1f, -1f, -2f, 1f, 3f, 4f, 4f, 3f }),
        new AudioEqualizerPreset("pop", "Поп", -4f, new[] { -1f, 2f, 4f, 4f, 1f, -1f, -1f, 1f, 2f, 2f }),
        new AudioEqualizerPreset("jazz", "Джаз", -4f, new[] { 3f, 2f, 1f, 2f, -1f, -1f, 0f, 1f, 2f, 3f }),
        new AudioEqualizerPreset("classical", "Классика", -5f, new[] { 4f, 3f, 2f, 1f, -1f, -1f, 0f, 2f, 3f, 4f }),
        new AudioEqualizerPreset("voice", "Речь", -3f, new[] { -4f, -2f, 1f, 3f, 4f, 3f, 1f, 0f, -1f, -2f })
    };

    public static string GetLegacyId(int profile) => profile switch
    {
        1 => "bass",
        2 => "clear",
        _ => "original"
    };

    public static int GetLegacyIndex(string id) => id switch
    {
        "bass" => 1,
        "clear" => 2,
        _ => 0
    };

    public static AudioEqualizerPreset? Find(string id) => BuiltIn.FirstOrDefault(profile => profile.Id == id);
}
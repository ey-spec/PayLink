namespace PayLink.Api.Modules.Fees.Domain;

public class ConfigSetting
{
    public string Key { get; private set; } = string.Empty;
    public string Value { get; private set; } = string.Empty;
    public DateTime UpdatedAt { get; private set; }

    private ConfigSetting() { }

    public ConfigSetting(string key, string value)
    {
        Key = key;
        Value = value;
        UpdatedAt = DateTime.UtcNow;
    }

    // Updates setting value and stamps the UTC update time.
    public void UpdateValue(string value)
    {
        Value = value;
        UpdatedAt = DateTime.UtcNow;
    }
}
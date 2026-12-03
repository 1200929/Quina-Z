using UnityEngine;

/// <summary>
/// O nome do jogador, guardado no PC (PlayerPrefs) para ficar entre sessões.
/// Em qualquer script: PlayerProfile.Name
/// Se o jogador nunca escreveu nada, gera um nome tipo "Jogador4821".
/// </summary>
public static class PlayerProfile
{
    private const string NameKey = "PlayerName";
    public const int MaxNameLength = 16;

    public static string Name
    {
        get
        {
            string saved = PlayerPrefs.GetString(NameKey, "");
            if (string.IsNullOrWhiteSpace(saved))
            {
                saved = "Jogador" + Random.Range(1000, 10000);
                PlayerPrefs.SetString(NameKey, saved);
                PlayerPrefs.Save();
            }
            return saved;
        }
        set
        {
            PlayerPrefs.SetString(NameKey, Sanitize(value));
            PlayerPrefs.Save();
        }
    }

    /// <summary>Tira espaços das pontas e corta ao tamanho máximo.</summary>
    public static string Sanitize(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string clean = raw.Trim();
        if (clean.Length > MaxNameLength) clean = clean.Substring(0, MaxNameLength);
        return clean;
    }
}

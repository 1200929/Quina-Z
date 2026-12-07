using UnityEngine;


[CreateAssetMenu(fileName = "PointsRules", menuName = "Quina-Z/Points Rules")]
public class PointsRules : ScriptableObject
{
    [Header("Armas de fogo / projéteis: pontos por acerto")]
    public int bodyHitPoints = 5;
    public int legHitPoints = 10;
    public int headHitPoints = 15;

    [Header("Armas de fogo / projéteis: kill (x Kill Reward do inimigo)")]
    public float headshotKillMultiplier = 1.3f;
    public float bodyKillMultiplier = 0.9f;
    [Tooltip("Kill com tiro nas pernas. Explosões contam sempre como corpo.")]
    public float legKillMultiplier = 0.9f;

    [Header("Corpo a corpo (ignora a parte do corpo)")]
    public int meleeHitPoints = 20;
    [Tooltip("Valor fixo, igual para todos os inimigos.")]
    public int meleeKillPoints = 140;

    [Header("Bónus por poucos acertos (multiplica a recompensa da kill)")]
    [Tooltip("Por ordem crescente de Max Hits: usa a primeira linha com Max Hits >= acertos. " +
             "Mais acertos do que a última linha = x1.")]
    public HitTier[] hitTiers =
    {
        new HitTier { maxHits = 1, multiplier = 1.3f },
        new HitTier { maxHits = 3, multiplier = 1.2f },
        new HitTier { maxHits = 8, multiplier = 1.1f },
    };

    [Header("Outros")]
    [Tooltip("O golpe que mata também dá os pontos de acerto, além da recompensa da kill.")]
    public bool killAlsoGivesHitPoints = false;
    [Tooltip("Acertos da mesma arma dentro deste tempo (segundos) contam como UM acerto " +
             "(chumbos de caçadeira, flecha explosiva + explosão).")]
    public float sameShotWindow = 0.05f;
    [Tooltip("Cada chumbo de um tiro de caçadeira dá pontos de acerto. Desligado = só uma vez por tiro.")]
    public bool pelletsGiveHitPointsEach = false;

    [System.Serializable]
    public struct HitTier
    {
        public int maxHits;
        public float multiplier;
    }

    public float HitCountMultiplier(int hits)
    {
        if (hitTiers != null)
            foreach (HitTier tier in hitTiers)
                if (hits <= tier.maxHits) return tier.multiplier;
        return 1f;
    }

    private static PointsRules current;

    public static PointsRules Current
    {
        get
        {
            if (current == null)
            {
                current = Resources.Load<PointsRules>("PointsRules");
                if (current == null) current = CreateInstance<PointsRules>();
            }
            return current;
        }
    }
}
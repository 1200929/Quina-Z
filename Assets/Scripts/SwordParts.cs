using UnityEngine;

public static class SwordParts
{
    public const int Count = 3;
    public static readonly bool[] Owned = new bool[Count];
    public static bool Has(int part) => part >= 0 && part < Count && Owned[part];
}
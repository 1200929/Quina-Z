using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Put this on the PLAYER prefab (next to WeaponManager). Picks up resting projectiles (arrows, spears...) when you
/// walk close to them, if you carry a weapon that takes them as ammo (ProjectileData: Retrieve Projectiles ticked and
/// the same Ammo Type). The server confirms the pickup, so two players can't both take the same arrow.
/// </summary>
public class ProjectileCollector : NetworkBehaviour
{
    [Tooltip("Found automatically on the same object if left empty.")]
    public WeaponManager weaponManager;
    [Tooltip("Seconds between looks for projectiles nearby.")]
    public float checkInterval = 0.15f;

    [Header("Debug")]
    [Tooltip("Once a second, write to the Console why nothing is being picked up.")]
    public bool logReasons = false;

    private float nextCheck;
    private float waitUntil;
    private float nextLog;

    private void Awake()
    {
        if (weaponManager == null) weaponManager = GetComponentInChildren<WeaponManager>();
    }

    private void Update()
    {
        if (!IsOwner) return;
        if (weaponManager == null)
        {
            if (logReasons && Time.time >= nextLog)
            {
                nextLog = Time.time + 1f;
                Debug.LogWarning("ProjectileCollector: no WeaponManager found on this player.", this);
            }
            return;
        }
        if (Time.time < nextCheck || Time.time < waitUntil) return;
        nextCheck = Time.time + checkInterval;

        Vector3 position = transform.position;
        var all = Projectile.All;

        if (logReasons) LogReasons(position, all);

        for (int i = 0; i < all.Count; i++)
        {
            Projectile projectile = all[i];
            if (projectile == null || !projectile.IsRetrievable) continue;

            float radius = projectile.retrieveRadius;
            if ((projectile.Center - position).sqrMagnitude > radius * radius) continue;
            if (FindWeaponFor(projectile.AmmoKey) == null) continue; // nothing carried takes it, or already full

            waitUntil = Time.time + 0.4f; // one request at a time, until the server has answered
            projectile.RequestRetrieveRpc();
            return;
        }
    }

    private void LogReasons(Vector3 position, System.Collections.Generic.List<Projectile> all)
    {
        if (Time.time < nextLog) return;
        nextLog = Time.time + 1f;

        int retrievable = 0;
        float nearest = float.MaxValue;
        Projectile nearestProjectile = null;

        foreach (Projectile p in all)
        {
            if (p == null || !p.IsRetrievable) continue;
            retrievable++;
            float distance = Vector3.Distance(p.Center, position);
            if (distance < nearest) { nearest = distance; nearestProjectile = p; }
        }

        string message = $"ProjectileCollector: {all.Count} projectiles in the world, {retrievable} can be picked up.";
        if (nearestProjectile != null)
        {
            bool accepted = FindWeaponFor(nearestProjectile.AmmoKey) != null;
            message += $" Nearest is {nearest:F1} m away (needs <= {nearestProjectile.retrieveRadius:F1}). " +
                       $"A carried weapon takes it: {accepted}" +
                       (accepted ? "." : " (check 'Retrieve Projectiles', the Ammo Type, and that the weapon isn't full).");
        }
        else if (all.Count > 0)
        {
            message += " None is marked retrievable: tick 'Retrieve Projectiles' on the ProjectileData that fires it, " +
                       "and note it only counts once the arrow has stopped (stuck or resting).";
        }
        Debug.Log(message, this);
    }

    /// <summary>The server confirmed the pickup: add the projectile to the weapon that takes it.</summary>
    [Rpc(SendTo.Owner)]
    public void GrantAmmoRpc(int ammoKey)
    {
        WeaponProjectile weapon = FindWeaponFor(ammoKey);
        if (weapon != null) weapon.AddAmmo(1);
    }

    private WeaponProjectile FindWeaponFor(int ammoKey)
    {
        for (int slot = 0; slot < 3; slot++)
        {
            if (weaponManager.GetWeapon(slot) is WeaponProjectile weapon && weapon.AcceptsAmmo(ammoKey))
                return weapon;
        }
        return null;
    }
}
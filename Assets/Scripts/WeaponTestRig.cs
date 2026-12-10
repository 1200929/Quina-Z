using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Test rig for recording every weapon from the same spot. Put it on an empty object in the stripped test scene
/// (run the scene as HOST: it only works on the server).
///
///   PageUp / PageDown : give the next / previous weapon (goes into slot 1 and is equipped)
///   Home              : teleport back to the Record Point (same position AND the same view angle every time)
///   End               : refill the ammo of every weapon
///   Delete            : put the current weapon away / bring it back (plays the draw animation)
///
/// Record Point: an empty object placed where you want the camera. Its position is where the player stands
/// (feet) and its rotation sets where you look (yaw and pitch). Use the Scene view to place it.
/// </summary>
public class WeaponTestRig : MonoBehaviour
{
    [Tooltip("Where the player is teleported. Rotation = where the view points.")]
    public Transform recordPoint;
    [Tooltip("Every weapon to test, in order. Right-click the component > 'Fill from Prefabs/weapons' to fill it.")]
    public List<Weapon> weapons = new List<Weapon>();
    [Tooltip("Inventory slot the tested weapon is put in (0 = first slot).")]
    [Range(0, 2)] public int slot = 0;
    [Tooltip("Teleport to the record point when the game starts and after every weapon change.")]
    public bool teleportOnWeaponChange = true;
    [Tooltip("Make the player unkillable while testing.")]
    public bool godMode = true;
    [Tooltip("Give the first weapon when the game starts.")]
    public bool giveFirstOnStart = true;

    private int index = -1;
    private WeaponManager manager;
    private PlayerMovement movement;

    private void Update()
    {
        if (!FindLocalPlayer()) return;

        if (godMode)
        {
            var health = manager.GetComponent<PlayerHealth>();
            if (health != null) health.godMode = true;
        }

        if (index < 0 && giveFirstOnStart && weapons.Count > 0)
        {
            Teleport();
            Give(0);
        }

        var kb = Keyboard.current;
        if (kb == null) return;

        if (kb.pageUpKey.wasPressedThisFrame) Give(index + 1);
        if (kb.pageDownKey.wasPressedThisFrame) Give(index - 1);
        if (kb.homeKey.wasPressedThisFrame) Teleport();
        if (kb.endKey.wasPressedThisFrame) Refill();
        if (kb.deleteKey.wasPressedThisFrame) ToggleHolster();
    }

    private bool FindLocalPlayer()
    {
        if (manager != null) return true;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.LocalClient == null || nm.LocalClient.PlayerObject == null) return false;

        manager = nm.LocalClient.PlayerObject.GetComponent<WeaponManager>();
        movement = nm.LocalClient.PlayerObject.GetComponent<PlayerMovement>();
        return manager != null;
    }

    private void Give(int newIndex)
    {
        if (weapons.Count == 0) return;
        index = (newIndex % weapons.Count + weapons.Count) % weapons.Count;

        Weapon prefab = weapons[index];
        if (prefab == null) return;

        manager.GiveWeapon(prefab, slot);
        manager.activeSlotIndex.Value = slot;
        Debug.Log($"[WeaponTestRig] {index + 1}/{weapons.Count}: {prefab.name}");

        if (teleportOnWeaponChange) Teleport();
    }

    private void Teleport()
    {
        if (recordPoint == null || manager == null) return;

        var controller = manager.GetComponent<CharacterController>();
        if (controller != null) controller.enabled = false;

        // Yaw on the player, pitch on the camera
        float yaw = recordPoint.eulerAngles.y;
        manager.transform.SetPositionAndRotation(recordPoint.position, Quaternion.Euler(0f, yaw, 0f));
        if (controller != null) controller.enabled = true;

        float pitch = Mathf.DeltaAngle(0f, recordPoint.eulerAngles.x);
        if (movement != null)
        {
            if (movement.playerCamera != null) movement.playerCamera.localRotation = Quaternion.Euler(pitch, 0f, 0f);

            // PlayerMovement keeps its own copy of the pitch: without this it snaps back on the next mouse move
            var field = typeof(PlayerMovement).GetField("xRotation",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field != null) field.SetValue(movement, pitch);
        }
    }

    // Showing the weapon again runs its OnEnable, which plays the draw animation
    private void ToggleHolster()
    {
        Weapon active = manager.ActiveWeapon;
        if (active == null) return;
        active.gameObject.SetActive(!active.gameObject.activeSelf);
    }

    private void Refill()
    {
        // The host owns its weapons, so their ammo can be reset directly
        for (int i = 0; i < 3; i++)
        {
            Weapon w = manager.GetWeapon(i);
            if (w != null) w.ResetAmmo();
        }
    }

    private void OnDrawGizmos()
    {
        if (recordPoint == null) return;
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(recordPoint.position, 0.3f);
        Gizmos.DrawRay(recordPoint.position + Vector3.up * 1.6f, recordPoint.forward * 1.5f);
    }

#if UNITY_EDITOR
    [ContextMenu("Fill from Prefabs/weapons")]
    private void FillFromFolder()
    {
        weapons.Clear();
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/weapons" }))
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileNameWithoutExtension(path).StartsWith("w_")) continue; // thrown/shot projectiles

            var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var weapon = go != null ? go.GetComponent<Weapon>() : null;
            if (weapon != null) weapons.Add(weapon);
        }
        weapons.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif
}
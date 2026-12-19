using UnityEngine;
using Unity.Cinemachine;
using UnityEngine.UI;
using TMPro;
public class PlayerHealth : MonoBehaviour
{
    [Range(1, 10)]
    [SerializeField] private int startingHealth = 10;
    [SerializeField] CinemachineCamera deathVirtualCamera;
    [SerializeField] Transform weaponCamera;
    [SerializeField] GameObject crosshair;
    [SerializeField] GameObject shieldContainer;
    [SerializeField] GameObject ammoContainer;
    [SerializeField] GameObject grenadeContainer;
    [SerializeField] TMP_Text grenadeCountText;
    [SerializeField] GameObject enemiesLeftText;
    [SerializeField] Image[] shieldBars;
    [SerializeField] GameObject gameOverContauiner;
    private int currentHealth;
    int gameOverCameraPriority = 20;
    bool isDead;
    PlayerVehicleController vehicles;

    public bool IsDead => isDead;
    // Seated in a vehicle, which takes the hits instead.
    public bool InVehicle
    {
        get
        {
            if (!vehicles) vehicles = GetComponent<PlayerVehicleController>();
            return vehicles && vehicles.IsSeated && vehicles.CurrentVehicle;
        }
    }

    void Awake()
    {
        // Hidden until the player picks up grenades, like the ammo UI before a weapon is picked up.
        if (grenadeContainer != null)
        {
            grenadeContainer.SetActive(false);
        }
    }

    void Start()
    {
        currentHealth = startingHealth;
        AdjustShieldBars();
    }

    public void TakeDamage(int damage)
    {
        TakeDamage(damage, transform.position + transform.forward);
    }

    // from: where the hit came from; the body falls away from it.
    public void TakeDamage(int damage, Vector3 from)
    {
        TakeDamage(damage, from, false);
    }

    // Damage from an explosion at center: if it kills, the body is thrown by it.
    public void TakeBlastDamage(int damage, Vector3 center)
    {
        TakeDamage(damage, center, true);
    }

    void TakeDamage(int damage, Vector3 from, bool blast)
    {
        if (isDead) return;
        if (InVehicle)
        {
            Vehicle vehicle = vehicles.CurrentVehicle;
            if (blast) vehicle.TakeBlastDamage(damage, from, 3f);
            else vehicle.TakeDamage(damage, from);
            return;
        }
        currentHealth -= damage;
        AdjustShieldBars();
        if (currentHealth <= 0)
        {
            Die(from, blast);
        }
    }

    // Killed outright, such as in a vehicle that blew up. blast: thrown by an explosion at from.
    public void Kill(Vector3 from, bool blast)
    {
        if (isDead) return;
        currentHealth = 0;
        AdjustShieldBars();
        Die(from, blast);
    }

    void Die(Vector3 from, bool blast)
    {
        isDead = true;
        Camera view = Camera.main;
        Vector3 lookingAlong = view ? view.transform.forward : transform.forward;

        // The body drops as a ragdoll and stays when the player is gone; the death camera watches it.
        PlayerBody body = GetComponentInChildren<PlayerBody>();
        Transform corpse = body ? body.Die(from, blast) : null;
        if (corpse && deathVirtualCamera) DeathCameraFollow.Follow(deathVirtualCamera, corpse, lookingAlong);

        weaponCamera.parent = null;
        deathVirtualCamera.Priority = gameOverCameraPriority;
        if (crosshair != null)
        {
            crosshair.SetActive(false);
        }
        if (shieldContainer != null)
        {
            shieldContainer.SetActive(false);
        }
        if (ammoContainer != null)
        {
            ammoContainer.SetActive(false);
        }
        if (grenadeContainer != null)
        {
            grenadeContainer.SetActive(false);
        }
        if (enemiesLeftText != null)
        {
            enemiesLeftText.SetActive(false);
        }
        gameOverContauiner.SetActive(true);
        StarterAssets.StarterAssetsInputs starterAssetsInputs = FindFirstObjectByType<StarterAssets.StarterAssetsInputs>();
        starterAssetsInputs.cursorLocked = false;
        starterAssetsInputs.SetCursorState(false);
        starterAssetsInputs.enabled = false;
        Destroy(this.gameObject);
    }

    public void UpdateGrenadeUI(int grenadesLeft)
    {
        if (grenadeContainer != null)
        {
            grenadeContainer.SetActive(true);
        }
        if (grenadeCountText != null)
        {
            grenadeCountText.text = grenadesLeft.ToString();
        }
    }

    void AdjustShieldBars()
    {
        for (int i = 0; i < shieldBars.Length; i++)
        {
            if (i < currentHealth)
            {
                shieldBars[i].gameObject.SetActive(true);
            }
            else
            {
                shieldBars[i].gameObject.SetActive(false);
            }
        }
    }
}
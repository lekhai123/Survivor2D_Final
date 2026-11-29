using UnityEngine;
using UnityEngine.Tilemaps;
using MyPooler;

public class WaveDirector : MonoBehaviour
{
    public static WaveDirector Instance { get; private set; }

    [Header("Spawn Settings")]
    [SerializeField] private string normalEnemyTag = "Enemy_Normal";
    [SerializeField] private string chestPoolTag = "TreasureChest";
    [SerializeField] private float baseSpawnInterval = 1.4f;
    [SerializeField] private float minSpawnInterval = 0.25f;
    [SerializeField] private float spawnRadius = 15f;

    [Header("Giới hạn số lượng quái trên map (Horde Mode)")]
    [SerializeField] private int baseMaxActiveEnemies = 60;
    [SerializeField] private int machineGunMaxEnemies = 160;
    [SerializeField] private int infinityCannonMaxEnemies = 280;

    [Header("Map Boundaries")]
    [SerializeField] private Tilemap groundTilemap;
    [SerializeField] private float spawnBorderPadding = 1.0f;

    [Header("Nhịp Elite & Tiến Hóa")]
    [SerializeField] private float eliteRespawnDelayAfterKill = 40f;
    [SerializeField] private float readyEvolutionEliteDelay = 8f;

    [Header("Progression Scaling")]
    public float timeMultiplier = 1f;

    private Transform playerTransform;
    private float spawnTimer;

    private int lastEvoStep = 0;
    private float nextEliteCountdown = 40f;
    private float evolutionReadyTimer = 0f;
    private bool bossSpawned = false;

    private Vector2 minBounds;
    private Vector2 maxBounds;
    private bool hasBounds = false;

    private void Awake()
    {
        Instance = this;
        machineGunMaxEnemies = 160;
        infinityCannonMaxEnemies = 280;
    }

    private void Start()
    {
        GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
        if (playerObj != null) playerTransform = playerObj.transform;

        nextEliteCountdown = eliteRespawnDelayAfterKill;
        CalculateMapBounds();
    }

    public void CalculateMapBounds()
    {
        // Ưu tiên lấy biên trực tiếp từ FixedMapManager
        if (FixedMapManager.Instance != null)
        {
            minBounds = FixedMapManager.Instance.MinBounds + Vector2.one * spawnBorderPadding;
            maxBounds = FixedMapManager.Instance.MaxBounds - Vector2.one * spawnBorderPadding;
            hasBounds = (maxBounds.x > minBounds.x && maxBounds.y > minBounds.y);
            if (hasBounds) return;
        }

        if (groundTilemap == null)
        {
            GameObject mapObj = GameObject.Find("Ground_Tilemap");
            if (mapObj != null) groundTilemap = mapObj.GetComponent<Tilemap>();
        }

        if (groundTilemap != null && groundTilemap.cellBounds.size.x > 1 && groundTilemap.cellBounds.size.y > 1)
        {
            groundTilemap.CompressBounds();
            Bounds bounds = groundTilemap.localBounds;
            Vector3 origin = groundTilemap.transform.position;

            minBounds = new Vector2(origin.x + bounds.min.x + spawnBorderPadding, origin.y + bounds.min.y + spawnBorderPadding);
            maxBounds = new Vector2(origin.x + bounds.max.x - spawnBorderPadding, origin.y + bounds.max.y - spawnBorderPadding);
            hasBounds = (maxBounds.x > minBounds.x && maxBounds.y > minBounds.y);
        }
    }

    private Vector2 ResolveSafeSpawnPos(Vector2 desiredPos)
    {
        if (!hasBounds) CalculateMapBounds();

        if (FixedMapManager.Instance != null)
            return FixedMapManager.Instance.GetSpawnPositionAroundPlayer(playerTransform.position, spawnRadius * 0.85f, spawnRadius * 1.25f);

        if (!hasBounds) return desiredPos;

        return new Vector2(
            Mathf.Clamp(desiredPos.x, minBounds.x, maxBounds.x),
            Mathf.Clamp(desiredPos.y, minBounds.y, maxBounds.y)
        );
    }

    private Vector2 ClampToMap(Vector2 pos)
    {
        if (!hasBounds) CalculateMapBounds();
        if (!hasBounds) return pos;
        return new Vector2(
            Mathf.Clamp(pos.x, minBounds.x, maxBounds.x),
            Mathf.Clamp(pos.y, minBounds.y, maxBounds.y)
        );
    }

    public int GetPlayerWeaponPowerTier()
    {
        if (WeaponManager.Instance == null || WeaponManager.Instance.equippedWeapons == null)
            return 0;

        int highestTier = 0;
        foreach (var w in WeaponManager.Instance.equippedWeapons)
        {
            if (w.data == null) continue;
            string raw = $"{w.data.name} {w.data.weaponName}".ToLowerInvariant();

            if (raw.Contains("daibac") || raw.Contains("đại bác") || raw.Contains("cannon") || raw.Contains("vodich") || raw.Contains("vô cực"))
                return 2;

            if (raw.Contains("lienthanh") || raw.Contains("liên thanh") || raw.Contains("smg") || raw.Contains("machine"))
                highestTier = Mathf.Max(highestTier, 1);
        }
        return highestTier;
    }

    private int GetCurrentMaxEnemies(int weaponTier)
    {
        if (weaponTier >= 2) return infinityCannonMaxEnemies;
        if (weaponTier == 1) return machineGunMaxEnemies;
        return baseMaxActiveEnemies;
    }

    public float GetPlayerThreatScaling()
    {
        float scale = 1f;
        if (WeaponManager.Instance != null)
        {
            scale += WeaponManager.Instance.activeArcanas.Count * 0.22f;
            foreach (var w in WeaponManager.Instance.equippedWeapons)
                scale += (w.currentLevel - 1) * 0.12f;
        }
        if (PlayerStats.Instance != null)
        {
            scale += Mathf.Max(0f, PlayerStats.Instance.bonusDamage) * 0.015f;
        }
        return scale;
    }

    private void Update()
    {
        if (playerTransform == null) return;

        float totalDuration = GameTimer.Instance != null ? Mathf.Max(30f, GameTimer.Instance.TotalTime) : 180f;
        float progress = GameTimer.Instance != null ? GameTimer.Instance.Progress : 0f;
        float elapsed = totalDuration * progress;

        int weaponTier = GetPlayerWeaponPowerTier();
        int currentEnemyCap = GetCurrentMaxEnemies(weaponTier);

        int currentEvoStep = Mathf.FloorToInt(elapsed / 20f);
        if (currentEvoStep > lastEvoStep && !bossSpawned)
        {
            lastEvoStep = currentEvoStep;
            timeMultiplier += 0.28f;
        }

        float weaponSpawnSpeedup = weaponTier == 2 ? 0.32f : (weaponTier == 1 ? 0.48f : 1.0f);
        float currentSpawnInterval = Mathf.Max(0.16f, Mathf.Lerp(baseSpawnInterval, minSpawnInterval, progress) * weaponSpawnSpeedup);

        if (elapsed < totalDuration - 15f && !bossSpawned)
        {
            if (EnemyController.ActiveEliteCount > 0)
            {
                nextEliteCountdown = eliteRespawnDelayAfterKill;
                evolutionReadyTimer = 0f;
            }
            else
            {
                nextEliteCountdown -= Time.deltaTime;
                if (nextEliteCountdown <= 0f)
                {
                    nextEliteCountdown = eliteRespawnDelayAfterKill;
                    evolutionReadyTimer = 0f;
                    int swarmSize = weaponTier >= 2 ? 90 : (weaponTier == 1 ? 55 : 18);
                    TriggerEliteWave(swarmSize, currentEnemyCap);
                }
                else
                {
                    bool readyToEvolve = WeaponManager.Instance != null && WeaponManager.Instance.HasAnyEvolutionReady();
                    if (readyToEvolve && !HasUncollectedChestOnMap())
                    {
                        evolutionReadyTimer += Time.deltaTime;
                        if (evolutionReadyTimer >= readyEvolutionEliteDelay)
                        {
                            evolutionReadyTimer = -30f;
                            nextEliteCountdown = eliteRespawnDelayAfterKill;
                            TriggerEliteWave(24, currentEnemyCap);
                        }
                    }
                    else if (evolutionReadyTimer > 0f)
                    {
                        evolutionReadyTimer = 0f;
                    }
                }
            }
        }

        if (progress >= 1f && !bossSpawned)
        {
            OnTimerFinished();
        }

        if (bossSpawned) return;

        spawnTimer -= Time.deltaTime;
        if (spawnTimer <= 0f)
        {
            int activeNow = EnemyController.ActiveCount;
            if (activeNow < currentEnemyCap)
            {
                int batchSize = 2;
                if (weaponTier >= 2)
                    batchSize = Random.Range(35, 55);
                else if (weaponTier == 1)
                    batchSize = Random.Range(20, 32);
                else if (progress >= 0.5f)
                    batchSize = 4;

                int spawnCount = Mathf.Min(batchSize, currentEnemyCap - activeNow);
                float baseAngle = Random.Range(0f, 360f);
                for (int i = 0; i < spawnCount; i++)
                {
                    float angle = baseAngle + (360f * i / Mathf.Max(1, spawnCount)) + Random.Range(-10f, 10f);
                    float dist = spawnRadius + Random.Range(-2f, 4.5f);
                    Vector2 offset = Quaternion.Euler(0f, 0f, angle) * Vector2.right * dist;
                    SpawnAtPosition((Vector2)playerTransform.position + offset, false, swarmFodder: true);
                }
            }
            spawnTimer = currentSpawnInterval;
        }
    }

    private bool HasUncollectedChestOnMap()
    {
        foreach (Transform tf in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (tf == null || !tf.gameObject.activeInHierarchy) continue;
            if (tf.name.Contains(chestPoolTag) && tf.TryGetComponent(out SpriteRenderer sr) && sr.enabled)
                return true;
        }
        return false;
    }

    public void OnTimerFinished()
    {
        if (bossSpawned) return;
        bossSpawned = true;
        SpawnFinalBossWithEscorts();
    }

    private void TriggerEliteWave(int swarmCount, int currentEnemyCap)
    {
        int availableSlots = Mathf.Max(0, currentEnemyCap - EnemyController.ActiveCount);
        int actualCount = Mathf.Min(swarmCount, availableSlots);

        if (actualCount > 0)
        {
            float startAngle = Random.Range(0f, 360f);
            for (int i = 0; i < actualCount; i++)
            {
                float angle = startAngle + i * (360f / actualCount);
                Vector2 offset = Quaternion.Euler(0, 0, angle) * Vector2.right * spawnRadius;
                SpawnAtPosition((Vector2)playerTransform.position + offset, false, swarmFodder: true);
            }
        }

        SpawnEnemyAroundPlayer(true);
    }

    private void SpawnFinalBossWithEscorts()
    {
        Vector2 bossPos = ResolveSafeSpawnPos((Vector2)playerTransform.position + Vector2.up * spawnRadius);

        GameObject boss = ObjectPooler.Instance.GetFromPool(normalEnemyTag, bossPos, Quaternion.identity);
        if (boss != null)
        {
            if (boss.TryGetComponent(out EnemyController enemy))
                enemy.SetupSpecialEnemy(isElite: true, isBoss: true);

            BossHellController hellAI = boss.GetComponent<BossHellController>() ?? boss.AddComponent<BossHellController>();
            hellAI.ActivateBoss(playerTransform, GetPlayerThreatScaling());
        }

        for (int i = 0; i < 3; i++)
        {
            float angle = i * 120f + 30f;
            Vector2 escortOffset = Quaternion.Euler(0f, 0f, angle) * Vector2.right * 3.2f;
            Vector2 escortPos = ClampToMap(bossPos + escortOffset);

            GameObject escort = ObjectPooler.Instance.GetFromPool(normalEnemyTag, escortPos, Quaternion.identity);
            if (escort != null && escort.TryGetComponent(out EnemyController eliteCtrl))
            {
                eliteCtrl.SetupSpecialEnemy(isElite: true, isBoss: false);
                BossEscortModifier escortMod = escort.GetComponent<BossEscortModifier>() ?? escort.AddComponent<BossEscortModifier>();
                escortMod.InitEscort(boss != null ? boss.transform : null, GetPlayerThreatScaling());
            }
        }
    }

    private void SpawnEnemyAroundPlayer(bool isElite)
    {
        Vector2 randomDir = Random.insideUnitCircle.normalized * spawnRadius;
        SpawnAtPosition((Vector2)playerTransform.position + randomDir, isElite, swarmFodder: false);
    }

    private void SpawnAtPosition(Vector2 pos, bool isElite, bool swarmFodder = false)
    {
        // Luôn phân bổ đều quanh rìa tầm nhìn Player, không bao giờ dồn 1 cục ở (0,0)
        Vector2 desiredOffset = pos - (Vector2)playerTransform.position;
        if (desiredOffset.sqrMagnitude < 4f)
            desiredOffset = Random.insideUnitCircle.normalized * spawnRadius;

        Vector2 safePos = ClampToMap((Vector2)playerTransform.position + desiredOffset);

        // Nếu bị kẹp vào cùng 1 góc map, đẩy ngược sang hướng thoáng bên trong map
        if (Vector2.Distance(safePos, playerTransform.position) < 7.5f && FixedMapManager.Instance != null)
            safePos = FixedMapManager.Instance.GetSpawnPositionAroundPlayer(playerTransform.position, spawnRadius * 0.8f, spawnRadius * 1.15f);

        GameObject obj = ObjectPooler.Instance.GetFromPool(normalEnemyTag, safePos, Quaternion.identity);
        if (obj != null && obj.TryGetComponent(out EnemyController enemy))
        {
            enemy.SetupSpecialEnemy(isElite, false);

            if (!isElite && swarmFodder)
            {
                SwarmFodderModifier mod = obj.GetComponent<SwarmFodderModifier>() ?? obj.AddComponent<SwarmFodderModifier>();
                mod.ApplySwarmSpeedBoost(1.22f);
            }
        }
    }

    private Vector3 prefabChestScale;
    private bool hasCachedChestScale = false;

    public void DropChestAt(Vector3 pos)
    {
        GameObject chest = ObjectPooler.Instance.GetFromPool(chestPoolTag, ClampToMap(pos), Quaternion.identity);
        if (chest == null) return;

        if (chest.transform.parent != null && chest.transform.parent.lossyScale != Vector3.one)
            chest.transform.SetParent(null, true);

        ChestScaleLocker locker = chest.GetComponent<ChestScaleLocker>() ?? chest.AddComponent<ChestScaleLocker>();
        // Khóa đúng Scale (8, 8, 1) của Prefab TreasureChest để rương Elite to bằng y hệt rương bình thường
        locker.LockExactScale(new Vector3(8f, 8f, 1f));
    }
}
public class ChestScaleLocker : MonoBehaviour
{
    private Vector3 lockedLocalScale = new Vector3(8f, 8f, 1f);
    private bool isLocked = false;

    public void LockExactScale(Vector3 targetScale)
    {
        lockedLocalScale = targetScale;
        isLocked = true;
        transform.localScale = lockedLocalScale;
    }

    private void OnEnable()
    {
        if (isLocked)
            transform.localScale = lockedLocalScale;
    }

    private void LateUpdate()
    {
        if (isLocked && transform.localScale != lockedLocalScale)
            transform.localScale = lockedLocalScale;
    }
}
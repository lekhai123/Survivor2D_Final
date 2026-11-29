using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace MyPooler
{
    public class ObjectPooler : MonoBehaviour
    {
        [System.Serializable]
        public class Pool
        {
            public string tag;
            public GameObject prefab;
            public int amount;
            public bool shouldExpandPool = true;
            public int extensionLimit;
        }

        private static ObjectPooler _instance;
        public static ObjectPooler Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindAnyObjectByType<ObjectPooler>();
                    if (_instance == null)
                    {
                        GameObject go = new GameObject("ObjectPooler_Auto");
                        _instance = go.AddComponent<ObjectPooler>();
                    }
                }
                return _instance;
            }
        }

        public bool isDebug = false;
        public bool shouldDestroyOnLoad = true;
        private int extensionSize;
        public List<Pool> pools = new List<Pool>();

        [System.NonSerialized] public Dictionary<string, Transform> parents = new Dictionary<string, Transform>();
        [System.NonSerialized] public Dictionary<string, Queue<GameObject>> poolDictionary = new Dictionary<string, Queue<GameObject>>();
        [System.NonSerialized] public Dictionary<string, List<GameObject>> activeObjects = new Dictionary<string, List<GameObject>>();
        [System.NonSerialized] public UnityAction onResetPools;

        void Awake()
        {
            if (_instance != null && _instance != this)
            {
                bool existingIsEmpty = _instance.pools == null || _instance.pools.Count == 0;
                bool currentHasPools = this.pools != null && this.pools.Count > 0;

                if (existingIsEmpty && currentHasPools)
                {
                    Destroy(_instance.gameObject);
                    _instance = this;
                }
                else
                {
                    Destroy(gameObject);
                    return;
                }
            }
            else
            {
                _instance = this;
            }

            if (!shouldDestroyOnLoad)
                DontDestroyOnLoad(gameObject);

            CreatePools();
        }

        private void OnDestroy()
        {
            if (_instance == this)
                _instance = null;
        }

        public GameObject GetFromPool(string tag, Vector3 position, Quaternion rotation)
        {
            if (poolDictionary == null || string.IsNullOrEmpty(tag) || !poolDictionary.ContainsKey(tag))
            {
                if (isDebug)
                    Debug.Log("Pool tag not found: " + tag);
                return null;
            }

            GameObject o = null;
            while (poolDictionary[tag].Count > 0 && o == null)
            {
                o = poolDictionary[tag].Dequeue();
            }

            if (o == null)
            {
                Pool currentPool = null;
                float extensionLimit = 0f;
                bool shouldExpandPool = false;
                if (pools != null)
                {
                    foreach (Pool p in pools)
                    {
                        if (p != null && p.tag == tag)
                        {
                            currentPool = p;
                            extensionLimit = p.extensionLimit;
                            shouldExpandPool = p.shouldExpandPool;
                            break;
                        }
                    }
                }

                if (currentPool != null && currentPool.prefab != null && shouldExpandPool)
                {
                    if (extensionLimit <= 0 || extensionSize < extensionLimit)
                    {
                        o = IncrementPool(currentPool);
                        extensionSize++;
                    }
                    else
                    {
                        return null;
                    }
                }
                else
                {
                    return null;
                }
            }

            if (o == null) return null;

            o.transform.position = position;
            o.transform.rotation = rotation;
            o.SetActive(true);

            IPooledObject pooledObj = o.GetComponent<IPooledObject>();
            if (pooledObj != null)
            {
                pooledObj.OnRequestedFromPool();
                onResetPools += pooledObj.DiscardToPool;
            }

            if (!activeObjects[tag].Contains(o))
                activeObjects[tag].Add(o);

            return o;
        }

        public void ReturnToPool(string tag, GameObject o)
        {
            if (o == null || poolDictionary == null || !poolDictionary.ContainsKey(tag))
                return;

            activeObjects[tag].Remove(o);
            if (!poolDictionary[tag].Contains(o))
                poolDictionary[tag].Enqueue(o);
            o.SetActive(false);

            IPooledObject pooledObj = o.GetComponent<IPooledObject>();
            if (onResetPools != null && pooledObj != null)
                onResetPools -= pooledObj.DiscardToPool;
        }

        public void ResetPool(string tag)
        {
            if (poolDictionary == null || !poolDictionary.ContainsKey(tag))
                return;

            List<GameObject> currentList = new List<GameObject>(activeObjects[tag]);
            foreach (GameObject go in currentList)
            {
                if (go == null) continue;
                IPooledObject pooled = go.GetComponent<IPooledObject>();
                if (pooled != null)
                    pooled.DiscardToPool();
                else
                    ReturnToPool(tag, go);
            }
            currentList.Clear();
        }

        public void ResetAllPools()
        {
            onResetPools?.Invoke();

            if (activeObjects == null) return;
            List<string> keys = new List<string>(activeObjects.Keys);
            foreach (string tag in keys)
            {
                List<GameObject> listCopy = new List<GameObject>(activeObjects[tag]);
                foreach (GameObject go in listCopy)
                {
                    if (go != null)
                        ReturnToPool(tag, go);
                }
            }
        }

        void CreatePools()
        {
            poolDictionary = new Dictionary<string, Queue<GameObject>>();
            parents = new Dictionary<string, Transform>();
            activeObjects = new Dictionary<string, List<GameObject>>();

            if (pools == null || pools.Count == 0)
                return;

            foreach (Pool pool in pools)
            {
                if (pool == null || string.IsNullOrEmpty(pool.tag) || pool.prefab == null)
                    continue;
                if (poolDictionary.ContainsKey(pool.tag))
                    continue;

                GameObject poolObject = new GameObject(pool.tag + "_Pool");
                poolObject.transform.SetParent(this.transform);
                parents.Add(pool.tag, poolObject.transform);
                activeObjects.Add(pool.tag, new List<GameObject>());

                Queue<GameObject> objectPool = new Queue<GameObject>();
                int immediateCount = Mathf.Min(pool.amount, 5);
                for (int i = 0; i < immediateCount; i++)
                {
                    GameObject o = Instantiate(pool.prefab);
                    o.SetActive(false);
                    objectPool.Enqueue(o);
                    o.transform.SetParent(poolObject.transform);
                }
                poolDictionary.Add(pool.tag, objectPool);
            }

            StartCoroutine(WarmupRemainingPoolsRoutine());
        }

        private IEnumerator WarmupRemainingPoolsRoutine()
        {
            if (pools == null) yield break;
            foreach (Pool pool in pools)
            {
                if (pool == null || string.IsNullOrEmpty(pool.tag) || pool.prefab == null) continue;
                if (!poolDictionary.ContainsKey(pool.tag)) continue;

                int target = Mathf.Clamp(pool.amount, 0, 80);
                Queue<GameObject> q = poolDictionary[pool.tag];
                Transform parent = parents[pool.tag];

                while (q.Count + activeObjects[pool.tag].Count < target)
                {
                    for (int batch = 0; batch < 4 && (q.Count + activeObjects[pool.tag].Count < target); batch++)
                    {
                        GameObject o = Instantiate(pool.prefab, parent);
                        o.SetActive(false);
                        q.Enqueue(o);
                    }
                    yield return null;
                }
            }
        }

        GameObject IncrementPool(Pool p)
        {
            GameObject obj = Instantiate(p.prefab);
            obj.transform.SetParent(parents[p.tag]);
            return obj;
        }
    }
}
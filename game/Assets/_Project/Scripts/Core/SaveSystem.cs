using System;
using System.IO;
using UnityEngine;

namespace LittleStorm.Core
{
    public interface ISaveable
    {
        void CaptureState(GameSaveData data);
        void RestoreState(GameSaveData data);
    }

    public class SaveSystem : MonoBehaviour
    {
        public static SaveSystem Instance { get; private set; }

        [SerializeField] private string fileName = "littlestorm_save.json";
        [SerializeField] private bool autoLoadOnStart = true;
        [SerializeField] private bool autoSaveOnApplicationQuit = true;

        public event Action<GameSaveData> OnSaved;
        public event Action<GameSaveData> OnLoaded;

        private string SavePath => Path.Combine(Application.persistentDataPath, fileName);

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Start()
        {
            if (autoLoadOnStart)
            {
                Load();
            }
        }

        private float autoSaveTimer;
        private const float AutoSaveInterval = 60f;

        private void Update()
        {
            autoSaveTimer += Time.unscaledDeltaTime;
            if (autoSaveTimer >= AutoSaveInterval)
            {
                autoSaveTimer = 0f;
                Save();
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && autoSaveOnApplicationQuit)
            {
                Save();
            }
        }

        private void OnApplicationQuit()
        {
            if (autoSaveOnApplicationQuit)
            {
                Save();
            }
        }

        public void Save()
        {
            var data = new GameSaveData();
            var saveables = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include);

            for (int i = 0; i < saveables.Length; i++)
            {
                if (saveables[i] is ISaveable saveable)
                {
                    saveable.CaptureState(data);
                }
            }

            string json = JsonUtility.ToJson(data, true);
            File.WriteAllText(SavePath, json);
            OnSaved?.Invoke(data);
        }

        public bool Load()
        {
            if (!File.Exists(SavePath))
            {
                return false;
            }

            string json = File.ReadAllText(SavePath);
            var data = JsonUtility.FromJson<GameSaveData>(json);
            if (data == null)
            {
                return false;
            }

            var saveables = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include);
            for (int i = 0; i < saveables.Length; i++)
            {
                if (saveables[i] is ISaveable saveable)
                {
                    saveable.RestoreState(data);
                }
            }

            OnLoaded?.Invoke(data);
            return true;
        }

        public void DeleteSave()
        {
            if (File.Exists(SavePath))
            {
                File.Delete(SavePath);
            }
        }
    }
}

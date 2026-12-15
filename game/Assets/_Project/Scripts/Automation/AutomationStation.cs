using System;
using LittleStorm.Core;
using LittleStorm.Data;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;

namespace LittleStorm.Automation
{
    [RequireComponent(typeof(Collider))]
    public class AutomationStation : MonoBehaviour, ISaveable
    {
        [Header("Configuration")]
        [SerializeField] private StationDefinition definition;
        [SerializeField] private bool startsBuilt = true;
        [SerializeField] private float playerTransferInterval = 0.09f;

        [Header("Diegetic Indicators")]
        [SerializeField] private Transform outputFillVisual;
        [SerializeField] private Renderer statusLightRenderer;
        [SerializeField] private Color workingColor = new Color(0.25f, 0.9f, 0.45f);
        [SerializeField] private Color fullColor = new Color(1f, 0.8f, 0.2f);
        [SerializeField] private Color pausedColor = new Color(0.9f, 0.3f, 0.25f);

        private int inputBuffer;
        private int outputBuffer;
        private float cycleTimer;
        private float transferTimer;
        private bool isBuilt;
        private CarryInventory nearbyInventory;

        public string StationId => definition != null ? definition.stationId : name;
        public int InputBuffer => inputBuffer;
        public int OutputBuffer => outputBuffer;
        public float OutputFillRatio => definition != null && definition.maxOutputBuffer > 0
            ? Mathf.Clamp01((float)outputBuffer / definition.maxOutputBuffer)
            : 0f;

        public event Action<AutomationStation> OnCycleCompleted;

        private void Awake()
        {
            if (TryGetComponent<Collider>(out var col)) col.isTrigger = true;
            isBuilt = startsBuilt;
            UpdateDiegeticVisuals(false);
        }

        public void Configure(StationDefinition def, bool builtInitially = true)
        {
            definition = def;
            isBuilt = builtInitially;
            UpdateDiegeticVisuals(false);
        }

        private void Update()
        {
            if (!isBuilt || definition == null) return;

            bool canRun = CanRunCycle();
            if (canRun)
            {
                cycleTimer += Time.deltaTime;
                if (cycleTimer >= definition.cycleDuration)
                {
                    cycleTimer -= definition.cycleDuration;
                    ExecuteCycle();
                }
            }

            HandlePlayerTransfer();
            UpdateDiegeticVisuals(canRun);
        }

        private bool CanRunCycle()
        {
            if (definition.outputResource == null) return false;
            if (outputBuffer >= definition.maxOutputBuffer) return false;

            if (definition.requiresSafeEnergyZone && !LightTower.IsPositionProtected(transform.position))
            {
                return false;
            }

            if (definition.kind == StationKind.Converter)
            {
                return inputBuffer >= definition.inputCostPerCycle;
            }

            return true;
        }

        private void ExecuteCycle()
        {
            if (definition.kind == StationKind.Converter)
            {
                inputBuffer = Mathf.Max(0, inputBuffer - definition.inputCostPerCycle);
            }

            outputBuffer = Mathf.Min(definition.maxOutputBuffer, outputBuffer + definition.outputAmountPerCycle);
            OnCycleCompleted?.Invoke(this);
        }

        private void HandlePlayerTransfer()
        {
            if (nearbyInventory == null) return;

            transferTimer -= Time.deltaTime;
            if (transferTimer > 0f) return;

            // 1. Collect ready output into player carry inventory
            if (outputBuffer > 0 && definition.outputResource != null)
            {
                int added = nearbyInventory.TryAdd(definition.outputResource.type, 1);
                if (added > 0)
                {
                    outputBuffer -= added;
                    transferTimer = playerTransferInterval;
                    return;
                }
            }

            // 2. Feed raw input from player into Converter station
            if (definition.kind == StationKind.Converter &&
                definition.inputResource != null &&
                inputBuffer < definition.maxInputBuffer)
            {
                if (nearbyInventory.TryConsume(definition.inputResource.type, 1))
                {
                    inputBuffer++;
                    transferTimer = playerTransferInterval;
                }
            }
        }

        private void UpdateDiegeticVisuals(bool isWorking)
        {
            if (outputFillVisual != null)
            {
                Vector3 scale = outputFillVisual.localScale;
                scale.y = Mathf.Max(0.05f, OutputFillRatio);
                outputFillVisual.localScale = scale;
            }

            if (statusLightRenderer != null)
            {
                Color targetColor = pausedColor;
                if (definition != null && outputBuffer >= definition.maxOutputBuffer)
                {
                    targetColor = fullColor;
                }
                else if (isWorking)
                {
                    targetColor = workingColor;
                }

                statusLightRenderer.material.color = targetColor;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.TryGetComponent<CarryInventory>(out var inv))
            {
                nearbyInventory = inv;
                transferTimer = 0f;
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (nearbyInventory != null && other.gameObject == nearbyInventory.gameObject)
            {
                nearbyInventory = null;
            }
        }

        public void CaptureState(GameSaveData data)
        {
            data.stations.RemoveAll(s => s.stationId == StationId);
            data.stations.Add(new StationSaveEntry
            {
                stationId = StationId,
                isBuilt = isBuilt,
                inputBuffer = inputBuffer,
                outputBuffer = outputBuffer
            });
        }

        public void RestoreState(GameSaveData data)
        {
            if (data.stations == null) return;
            for (int i = 0; i < data.stations.Count; i++)
            {
                if (data.stations[i].stationId != StationId) continue;
                isBuilt = data.stations[i].isBuilt;
                inputBuffer = data.stations[i].inputBuffer;
                outputBuffer = data.stations[i].outputBuffer;
                UpdateDiegeticVisuals(false);
                break;
            }
        }
    }
}

// EmissionFlicker v1.0 - PBR_Mobile自发光闪烁脚本（脚本挂载到模型上）
// EmissionFlicker v1.1 - 缓存ShaderPropertyID，优化材质获取逻辑，消除硬编码字符串
// EmissionFlicker v1.2 - 修复 _EmissionScale 初始为 0 时无法闪烁、以及编辑态基准被脚本写入值污染导致闪烁衰减的问题
// EmissionFlicker v1.3 - fallbackBaseEmissionScale 支持运行时实时修改（改动后下一帧立即生效，无需重启/重新初始化）
// EmissionFlicker v1.4 - 修复自发光参数0时无法闪烁的问题，支持PBR_Mobile_NEW.shader，添加"基准强度"参数。
// EmissionFlicker v1.5 - 移除"基准强度"参数，"最大亮度倍数"直接作为实际自发光的最高值。
using UnityEngine;

namespace Vic.Runtime
{
    /// 自发光闪烁组件 - 运行时自动控制材质的自发光强度闪烁
    [ExecuteAlways]
    public class EmissionFlicker : MonoBehaviour
    {
        [Header("闪烁设置")]
        [Tooltip("是否启用闪烁")]
        public bool enableFlicker = true;

        [Tooltip("闪烁速度")]
        [Range(0.1f, 20f)]
        public float flickerSpeed = 5.0f;

        [Tooltip("最小亮度倍数（相对于材质自身的 _EmissionScale）")]
        [Range(0f, 4f)]
        public float minIntensity = 0.2f;

        [Tooltip("最大亮度（实际自发光的最高值，直接写入材质的 _EmissionScale）")]
        [Range(1f, 5f)]
        public float maxIntensity = 1.5f;

        [Tooltip("闪烁曲线强度（越大闪烁越明显）")]
        [Range(1f, 5f)]
        public float curvePower = 2.0f;

        [Header("目标设置")]
        [Tooltip("目标渲染器（留空则自动获取）")]
        public Renderer targetRenderer;

        [Tooltip("材质索引（如果有多个材质）")]
        public int materialIndex = 0;

        private static readonly int EmissionScaleID = Shader.PropertyToID("_EmissionScale");

        private Material _material;
        private float _baseEmissionScale;      // 闪烁计算基准（材质自身的 _EmissionScale）
        private float _restoreEmissionScale;  // 关闭组件时写回材质的原始值
        private float _lastAppliedValue;      // 脚本最后一次写入材质的值（用于识别被污染的材质值）
        private bool _hasAppliedValue;
        private float _time;
        private bool _initialized;

        private void OnEnable()
        {
            Initialize();
        }

        private void Update()
        {
            if (!enableFlicker || !_initialized || _material == null)
                return;

            _time += Time.deltaTime;

            float t = Mathf.Sin(_time * flickerSpeed) * 0.5f + 0.5f;
            t = Mathf.Pow(t, curvePower);

            // 最大亮度倍数直接作为实际自发光的最高值（不再乘基准强度）；
            // 最小值仍为 基准强度 × 最小亮度倍数，并保证不超过最高值
            float maxScale = maxIntensity;
            float minScale = Mathf.Min(_baseEmissionScale * minIntensity, maxScale);

            float currentScale = Mathf.Lerp(minScale, maxScale, t);

            _material.SetFloat(EmissionScaleID, currentScale);
            _lastAppliedValue = currentScale;
            _hasAppliedValue = true;
        }

        private void OnDisable()
        {
            if (_initialized && _material != null)
            {
                // 还原材质原始自发光强度，避免把闪烁后的数值留在材质资产上
                _material.SetFloat(EmissionScaleID, _restoreEmissionScale);
            }
            _hasAppliedValue = false;
        }

        private void OnValidate()
        {
            Initialize();
        }

        /// 重新以材质当前值为基准（忽略脚本自己写入的波形值）
        public void ResetBaseIntensity()
        {
            if (!_initialized || _material == null)
                return;

            float current = _material.GetFloat(EmissionScaleID);
            if (!IsPollutedValue(current))
            {
                _restoreEmissionScale = current;
                ResolveBase(current);
            }
            _time = 0f;
        }

        private void Initialize()
        {
            _initialized = false;

            if (targetRenderer == null)
                targetRenderer = GetComponent<Renderer>();

            if (targetRenderer == null)
            {
                Debug.LogWarning($"EmissionFlicker: 未找到 Renderer 组件在 {gameObject.name}");
                return;
            }

            _material = GetTargetMaterial();
            if (_material == null)
            {
                Debug.LogWarning($"EmissionFlicker: 未找到材质索引 {materialIndex} 在 {gameObject.name}");
                return;
            }

            if (!_material.HasProperty(EmissionScaleID))
            {
                Debug.LogWarning($"EmissionFlicker: 材质 {_material.name} 没有 _EmissionScale 属性");
                return;
            }

            float current = _material.GetFloat(EmissionScaleID);

            // 编辑态（ExecuteAlways + sharedMaterials）下材质里的值可能是脚本自己写入的结果，
            // 这种值不能当作新基准，否则基准会被波形逐次拉低直到 0，闪烁随之消失
            if (!IsPollutedValue(current))
            {
                _restoreEmissionScale = current;
                ResolveBase(current);
            }

            _time = 0f;
            _initialized = true;
        }

        /// 判断材质当前值是否为脚本自己写入的波形值（污染值）
        private bool IsPollutedValue(float materialValue)
        {
            return _hasAppliedValue && Mathf.Approximately(materialValue, _lastAppliedValue);
        }

        /// 计算闪烁基准：取材质自身的 _EmissionScale
        private void ResolveBase(float materialValue)
        {
            _baseEmissionScale = materialValue > 0.0001f ? materialValue : 0f;
        }

        private Material GetTargetMaterial()
        {
            var materials = Application.isPlaying
                ? targetRenderer.materials
                : targetRenderer.sharedMaterials;

            return materialIndex < materials.Length ? materials[materialIndex] : null;
        }
    }
}

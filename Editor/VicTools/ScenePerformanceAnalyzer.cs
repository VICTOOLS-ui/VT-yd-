//【性能分析1.5】 优化未使用资源扫码准确度，精确查找BuildSetting中添加场景的资源使用，添加（扫描所有场景）选项
//【性能分析1.6】- 优化未使用资源扫描和删除逻辑，修复 Prefab 嵌套依赖检测问题
//【性能分析1.7】 对象统计模块添加静态对象统计快速选择
//【性能分析1.8】 重构：版本号移至本类，与 ScenesTools/ProjectTools 等脚本保持一致
//【性能分析1.9】 优化信息交互界面。
//【性能分析2.0】 场景基本信息分栏中添加重要资源占比统计，并且可以快速查看定位资源。

using UnityEngine;
using UnityEditor;
using UnityEngine.Video;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using Object = UnityEngine.Object;
using Vic.Editor;

namespace VicTools
{
    /// 场景性能分析器 - 提供详细的场景性能分析报告
    public class ScenePerformanceAnalyzer : SubWindow
    {
        /// 性能分析器窗口标签名（包含版本号），与 ScenesTools / ProjectTools 等脚本一致，由本类自行管理
        public const string WindowName = "[性能分析 v2.0]";

        // 性能数据
        private PerformanceData _performanceData;
        private Vector2 _scrollPosition;
        private bool _autoRefresh = false;
        private bool _debugMode = false; // 调试模式开关
        private float _lastRefreshTime;
        private const float RefreshInterval = 2.0f; // 自动刷新间隔（秒）

        // 批量加入资源箱的数量阈值：超过该数量时点击【确定添加】先弹确认框
        private const int ResourceBoxBatchConfirmThreshold = 30;

        // 清单中「被当前已加载场景引用」资源的文本颜色（蓝色）
        private static readonly Color SceneReferencedTextColor = new Color(0.35f, 0.65f, 1f);

        // 分类统计
        private readonly Dictionary<string, int> _objectCountByType = new();
        private readonly Dictionary<string, long> _memoryUsageByType = new();
        private readonly Dictionary<string, List<GameObject>> _objectsByType = new();
        private readonly Dictionary<string, List<GameObject>> _componentObjects = new();
        
        // 资源统计
        private readonly List<Material> _allMaterials = new();
        private readonly List<Texture> _allTextures = new();

        // 重要资源占比统计（模型 / 贴图 / 动画 / 音频 / 视频 / 场景 / 光照数据 / 配置数据）
        private readonly List<ResourceCategoryStat> _resourceCategoryStats = new();
        private bool _resourceCategoryDirty = true;
        private bool _resourceCategoryForceRefresh;
        private double _lastResourceCollectTime;
        // 已加载场景依赖集合缓存（GetDependencies 开销较大，场景集合未变化时复用）
        private string _sceneDependencyCacheKey;
        private HashSet<string> _sceneDependencyCache;
        private static Texture2D _resourceCategoryDotTexture;
        // 色点点击后待打开清单窗口的类别（在重绘阶段打开，避免在事件处理中直接开窗）
        private ResourceCategoryStat _pendingCategoryWindow;
        
        // 渲染统计
        private int _totalTriangles;
        private int _totalVertices;
        private long _totalTextureMemory;
        
        // 性能警告
        private readonly List<PerformanceWarning> _performanceWarnings = new List<PerformanceWarning>();
        
        // 全局光照检查相关
        private readonly List<GameObject> _contributeGIObjects = new();
        private readonly List<GameObject> _receiveGIObjects = new();
        private readonly List<GameObject> _staticBatchingObjects = new();
        private readonly Dictionary<string, List<GameObject>> _giObjectsByType = new();
        
        // 静态对象相关
        private readonly List<GameObject> _staticObjects = new();
        
        // 错误对象相关
        private readonly List<GameObject> _errorObjects = new();
        private readonly Dictionary<string, List<GameObject>> _errorObjectsByType = new();

        // 资源利用率检查相关
        private readonly List<string> _unusedResources = new();
        private readonly Dictionary<string, List<string>> _unusedResourcesByType = new();
        private readonly Dictionary<string, bool> _resourceTypeFilters = new(); // 资源类型筛选状态
        private bool _isScanningResources = false;
        private Vector2 _resourceScrollPosition;
        private System.DateTime _lastResourceScanTime = System.DateTime.MinValue;
        private bool _isSingleSelectMode = false; // 单选模式状态
        private bool _scanAllScenes = false; // 是否扫描项目中的所有场景文件（而不仅仅是 Build Settings 中的）
        
        // 资源依赖信息 - 在扫描时收集，删除时使用
        private readonly Dictionary<string, List<string>> _resourceReferences = new(); // 资源 -> 引用它的资源列表
        
        // 用户可配置的排除列表
        private readonly List<string> _excludedPaths = new(); // 排除的路径列表
        private readonly List<string> _excludedPatterns = new(); // 排除的模式（通配符）
        private bool _showExclusionSettings = true; // 是否显示排除设置
        private Vector2 _exclusionScrollPosition;
        private string _newExclusionPath = ""; // 新排除路径输入
        private string _newExclusionPattern = ""; // 新排除模式输入
        
        // 资源使用情况缓存 - 智能缓存系统
        private readonly Dictionary<string, ResourceCacheEntry> _resourceUsageCache = new();
        internal const float CACHE_EXPIRY_TIME = 300f; // 缓存过期时间（秒）- 5分钟
        private const float CACHE_CLEANUP_INTERVAL = 60f; // 缓存清理间隔（秒）
        private float _lastCacheCleanupTime = 0f;

        // 模块显示开关
        private bool _showSelectedObjectInfo = true;
        private bool _showSceneInfo = true;
        private bool _showMemoryUsage = true;
        private bool _showObjectStatistics = true;
        private bool _showGlobalIllumination = true;
        private bool _showPerformanceWarnings = true;
        private bool _showDetailedStatisticsSection = true;
        private bool _showResourceUtilization = true;

        private bool _duo1 = true;
        private bool _duo2 = false;
        private bool _duo3 = false;
        private bool _duo4 = false;
        private bool _duo5 = false;
        private bool _duo6 = false;
        private bool _duo7 = false;
        private bool _duo8 = true;

        public ScenePerformanceAnalyzer(string name, EditorWindow parent) : base(WindowName, parent)
        {
            _performanceData = new PerformanceData();
        }

        // ReSharper disable Unity.PerformanceAnalysis
        public override void OnEnable()
        {
            base.OnEnable();
            // 加载模块显示开关的存档设置
            LoadModuleToggleStates();
            // 加载排除列表设置
            LoadExclusionSettings();
            // 加载扫描选项
            _scanAllScenes = EditorPrefs.GetBool("VicTools_ScanAllScenes", false);
            RefreshPerformanceData();
        }

        public override void OnDisable()
        {
            base.OnDisable();
            // 保存模块显示开关的存档设置
            SaveModuleToggleStates();
        }

        public override void OnFocus()
        {
            base.OnFocus();
        }

        public override void OnLostFocus()
        {
            base.OnLostFocus();
        }

        public override void OnDestroy()
        {
            base.OnDestroy();

            // 释放图例圆点贴图（HideAndDontSave 不会自动回收）
            if (_resourceCategoryDotTexture != null)
            {
                Object.DestroyImmediate(_resourceCategoryDotTexture);
                _resourceCategoryDotTexture = null;
            }
        }

        public override void OnHierarchyChange()
        {
            base.OnHierarchyChange();
            // 层级变化（切换场景、增删对象）后重要资源占比需要重新统计（绘制时按节流触发，避免拖拽时频繁扫描）
            _resourceCategoryDirty = true;
            InvalidateResourceCategoryDependencyCache();
            // 当场景层级发生变化时，可以触发性能数据刷新
            if (_autoRefresh)
            {
                RefreshPerformanceData();
            }
        }

        // ReSharper disable Unity.PerformanceAnalysis
        public override void OnGUI()
        {
            var style = EditorStyle.Get;

            // 获取主窗口宽度用于布局
            var windowWidth = Parent ? Parent.position.width : 460;
            var contentWidth = Mathf.Max(windowWidth - 30, 200); // 减少边距到20，最小宽度260

            // 主容器 - 设置精确宽度避免滚动条
            EditorGUILayout.BeginVertical(style.area, GUILayout.Width(contentWidth));
            
            // 标题行 - 精确宽度控制
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("★ 场景性能分析报告", style.subheading, GUILayout.Width(contentWidth - 190));
            
            // 自动刷新开关
            _autoRefresh = base.CreateToggleWithStyle("自动刷新", _autoRefresh, 
                (newValue) => {
                    _autoRefresh = newValue;
                }, null, null, null, 60);
            
            // 手动刷新按钮
            GUI.backgroundColor = Color.yellow;
            if (GUILayout.Button("刷新数据", style.normalButton, GUILayout.Width(80)))
            {
                RefreshPerformanceData();
            }
            GUI.backgroundColor = Color.white;
            
            EditorGUILayout.EndHorizontal();
            
            DrawModuleToggleControls(style, contentWidth);

            // 自动刷新逻辑
            if (_autoRefresh && (Time.realtimeSinceStartup - _lastRefreshTime) > RefreshInterval)
            {
                RefreshPerformanceData();
            }

            // 滚动视图 - 精确宽度控制，禁用水平滚动
            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition, GUIStyle.none, GUIStyle.none);
            // EditorGUILayout.BeginVertical();
            // 选中对象三角面数信息
            if (_showSelectedObjectInfo)
            {GUI.contentColor = Color.cyan;
            if (EditorStyle.DrawSubheadingFoldout(ref _duo1, "选中对象信息", style.subheading))
            {
                DrawSelectedObjectTriangleInfo(style.area, style.subheading, style.normalfont, contentWidth);
            }
            GUI.contentColor = Color.white;}
            // 性能警告
            if (_showPerformanceWarnings){
                GUI.contentColor = Color.red;
                DrawPerformanceWarningsSection(style.area, style.subheading, style.normalfont, contentWidth);
                GUI.contentColor = Color.white;
            }
            // 场景基本信息
            if (_showSceneInfo){
                if (EditorStyle.DrawSubheadingFoldout(ref _duo2, "场景基本信息", style.subheading))
                DrawSceneInfoSection(style.area, style.subheading, style.normalfont, contentWidth);
            }
            // 渲染管线信息
            // DrawRenderPipelineSection(style.area, style.subheading, style.normalfont, contentWidth);
            
            // 内存使用情况
            if (_showMemoryUsage){
                if (EditorStyle.DrawSubheadingFoldout(ref _duo3, "内存使用情况", style.subheading))
                DrawMemoryUsageSection(EditorStyles.textField, style.subheading, style.normalfont, contentWidth);
            }
            // 对象统计
            if (_showObjectStatistics){
                if (EditorStyle.DrawSubheadingFoldout(ref _duo4, "对象统计", style.subheading))
                DrawObjectStatisticsSection(style.area, style.subheading, style.normalfont, contentWidth);
            }
            // 全局光照检查
            if (_showGlobalIllumination){
                if (EditorStyle.DrawSubheadingFoldout(ref _duo5, "全局光照检查", style.subheading))
                DrawGlobalIlluminationSection(style.area, style.subheading, style.normalfont, contentWidth);
            }
            // 资源利用率检查
            if (_showResourceUtilization){
                if (EditorStyle.DrawSubheadingFoldout(ref _duo8, "资源利用率检查", style.subheading))
                DrawResourceUtilizationSection(style.area, style.subheading, style.normalfont, contentWidth);
            }
            // 详细统计和三角面数信息 - 水平布局
            // EditorGUILayout.BeginHorizontal(GUILayout.Width(400));
            // 详细统计
            if (_showDetailedStatisticsSection){
                if (EditorStyle.DrawSubheadingFoldout(ref _duo7, "详细统计", style.subheading))
                DrawDetailedStatisticsSection(style.area, style.subheading, style.normalfont, contentWidth);
            }
            // EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndScrollView();
            // EditorGUILayout.EndVertical();
            EditorGUILayout.EndVertical();
        }

        /// 绘制模块开关控制
        private void DrawModuleToggleControls(EditorStyle style, float contentWidth)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            // EditorGUILayout.LabelField("模块显示控制", style.subheading);

            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));

            // 第一行开关
            _showSelectedObjectInfo = CreateToggleWithStyle("选中对象信息", _showSelectedObjectInfo,
                (newValue) => { _showSelectedObjectInfo = newValue; }, null, null, null, 90);

            _showSceneInfo = CreateToggleWithStyle("场景基本信息", _showSceneInfo,
                (newValue) => { _showSceneInfo = newValue; }, null, null, null, 90, 20);

            _showMemoryUsage = CreateToggleWithStyle("内存使用情况", _showMemoryUsage,
                (newValue) => { _showMemoryUsage = newValue; }, null, null, null, 90, 20);

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));

            // 第二行开关
            _showObjectStatistics = CreateToggleWithStyle("对象统计", _showObjectStatistics,
                (newValue) => { _showObjectStatistics = newValue; }, null, null, null, 60, 20);

            _showGlobalIllumination = CreateToggleWithStyle("全局光照检查", _showGlobalIllumination,
                (newValue) => { _showGlobalIllumination = newValue; }, null, null, null, 90, 20);

            _showPerformanceWarnings = CreateToggleWithStyle("性能警告", _showPerformanceWarnings,
                (newValue) => { _showPerformanceWarnings = newValue; }, null, null, null, 60, 20);
            
            _showDetailedStatisticsSection = CreateToggleWithStyle("详细统计", _showDetailedStatisticsSection,
                (newValue) => { _showDetailedStatisticsSection = newValue; }, null, null, null, 60, 20);

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));

            // 第三行开关 - 资源利用率检查
            bool newShowResourceUtilization = CreateToggleWithStyle("资源利用检查", _showResourceUtilization,
                null, null, null, null, 90, 20);

            // 展开 / 折叠按钮 - 批量控制各分节（_duo1 ~ _duo7）的折叠状态
            // 勾选"资源利用检查"时会独占显示（其余分节全部关闭），此时隐藏这两个按钮
            if (!_showResourceUtilization)
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("▼ 展开", "展开全部分节内容"), style.normalButton,
                        GUILayout.Width(60), GUILayout.Height(20)))
                {
                    SetDuoFoldoutState(true);
                }
                if (GUILayout.Button(new GUIContent("▶ 折叠", "折叠全部分节内容"), style.normalButton,
                        GUILayout.Width(60), GUILayout.Height(20)))
                {
                    SetDuoFoldoutState(false);
                }
            }

            // 检测状态变化
            if (newShowResourceUtilization != _showResourceUtilization)
            {
                string prefix = "VicTools.ScenePerformanceAnalyzer.";
                
                if (newShowResourceUtilization)
                {
                    // 激活资源利用检查时，先保存当前状态到备份键
                    EditorPrefs.SetBool(prefix + "Backup.ShowSelectedObjectInfo", _showSelectedObjectInfo);
                    EditorPrefs.SetBool(prefix + "Backup.ShowSceneInfo", _showSceneInfo);
                    EditorPrefs.SetBool(prefix + "Backup.ShowMemoryUsage", _showMemoryUsage);
                    EditorPrefs.SetBool(prefix + "Backup.ShowObjectStatistics", _showObjectStatistics);
                    EditorPrefs.SetBool(prefix + "Backup.ShowGlobalIllumination", _showGlobalIllumination);
                    EditorPrefs.SetBool(prefix + "Backup.ShowPerformanceWarnings", _showPerformanceWarnings);
                    EditorPrefs.SetBool(prefix + "Backup.ShowDetailedStatisticsSection", _showDetailedStatisticsSection);
                    
                    // 然后关闭所有其他模块
                    _showSelectedObjectInfo = false;
                    _showSceneInfo = false;
                    _showMemoryUsage = false;
                    _showObjectStatistics = false;
                    _showGlobalIllumination = false;
                    _showPerformanceWarnings = false;
                    _showDetailedStatisticsSection = false;
                }
                else
                {
                    // 关闭资源利用检查时，从备份键恢复设置
                    _showSelectedObjectInfo = EditorPrefs.GetBool(prefix + "Backup.ShowSelectedObjectInfo", true);
                    _showSceneInfo = EditorPrefs.GetBool(prefix + "Backup.ShowSceneInfo", true);
                    _showMemoryUsage = EditorPrefs.GetBool(prefix + "Backup.ShowMemoryUsage", true);
                    _showObjectStatistics = EditorPrefs.GetBool(prefix + "Backup.ShowObjectStatistics", true);
                    _showGlobalIllumination = EditorPrefs.GetBool(prefix + "Backup.ShowGlobalIllumination", true);
                    _showPerformanceWarnings = EditorPrefs.GetBool(prefix + "Backup.ShowPerformanceWarnings", true);
                    _showDetailedStatisticsSection = EditorPrefs.GetBool(prefix + "Backup.ShowDetailedStatisticsSection", true);
                }
                
                _showResourceUtilization = newShowResourceUtilization;
            }

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        /// 批量设置各分节的折叠状态（_duo1 ~ _duo7）
        /// <param name="expanded">true = 全部展开，false = 全部收起</param>
        private void SetDuoFoldoutState(bool expanded)
        {
            _duo1 = expanded;
            _duo2 = expanded;
            _duo3 = expanded;
            _duo4 = expanded;
            _duo5 = expanded;
            _duo6 = expanded;
            _duo7 = expanded;

            // 立即刷新主窗口，让折叠状态马上生效
            Parent?.Repaint();
        }

        /// 刷新性能数据
        private void RefreshPerformanceData()
        {
            _performanceData = new PerformanceData();
            _objectCountByType.Clear();
            _memoryUsageByType.Clear();
            _objectsByType.Clear();
            _componentObjects.Clear();
            _performanceWarnings.Clear();
            
            _allMaterials.Clear();
            _allTextures.Clear();
            
            _totalTriangles = 0;
            _totalVertices = 0;
            _totalTextureMemory = 0;

            CollectSceneData();
            AnalyzePerformance();
            _lastRefreshTime = Time.realtimeSinceStartup;

            // 场景数据有变化，重要资源占比需要重新统计
            _resourceCategoryDirty = true;
            InvalidateResourceCategoryDependencyCache();
        }

        /// 收集场景数据
        private void CollectSceneData()
        {
            var allGameObjects = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
            _performanceData.totalObjects = allGameObjects.Length;
            
            // 调试信息：开始错误检测
            int checkedObjects = 0;

            var uniqueMaterials = new HashSet<Material>();
            var uniqueTextures = new HashSet<Texture>();

            // 清空全局光照相关数据
            _contributeGIObjects.Clear();
            _receiveGIObjects.Clear();
            _staticBatchingObjects.Clear();
            _giObjectsByType.Clear();
            _performanceData.contributeGICount = 0;
            
            // 清空静态对象数据
            _staticObjects.Clear();
            _performanceData.staticObjectCount = 0;
            
            // 清空错误对象数据
            _errorObjects.Clear();
            _errorObjectsByType.Clear();
            _performanceData.errorObjectCount = 0;

            foreach (var gameObject in allGameObjects)
            {
                var objectType = GetObjectType(gameObject);
                
                // 统计对象类型数量
                if (!_objectCountByType.TryAdd(objectType, 1))
                    _objectCountByType[objectType]++;

                // 存储对象引用以便交互选择
                if (!_objectsByType.ContainsKey(objectType))
                    _objectsByType[objectType] = new List<GameObject>();
                _objectsByType[objectType].Add(gameObject);
                
                // 检查是否为静态对象（只要有一项静态标志被勾选即判断为静态）
                if (GameObjectUtility.GetStaticEditorFlags(gameObject) != 0)
                {
                    _staticObjects.Add(gameObject);
                    _performanceData.staticObjectCount++;
                }
                
                // 检查错误对象（SerializedObjectNotCreatableException: Object at index 0 is null）
                CheckForErrorObjects(gameObject);
                checkedObjects++;

                // 收集渲染数据
                var sceneDataRenderer = gameObject.GetComponent<Renderer>();
                if (sceneDataRenderer)
                {
                    var meshFilter = gameObject.GetComponent<MeshFilter>();
                    if (meshFilter && meshFilter.sharedMesh)
                    {
                        _totalTriangles += meshFilter.sharedMesh.triangles.Length / 3;
                        _totalVertices += meshFilter.sharedMesh.vertexCount;
                    }

                    // 收集材质
                    foreach (var material in sceneDataRenderer.sharedMaterials)
                    {
                        if (material)
                        {
                            uniqueMaterials.Add(material);
                        }
                    }

                    // 检查全局光照设置
                    CheckGlobalIlluminationSettings(gameObject, sceneDataRenderer);
                }

                // 特殊组件统计
                if (gameObject.GetComponent<Light>())
                {
                    _performanceData.lightCount++;
                    AddComponentObject("Light", gameObject);
                }
                if (gameObject.GetComponent<ParticleSystem>())
                {
                    _performanceData.particleSystemCount++;
                    AddComponentObject("ParticleSystem", gameObject);
                }
                if (gameObject.GetComponent<Camera>())
                {
                    _performanceData.cameraCount++;
                    AddComponentObject("Camera", gameObject);
                }
                if (gameObject.GetComponent<Collider>())
                {
                    _performanceData.colliderCount++;
                    AddComponentObject("Collider", gameObject);
                }
                if (gameObject.GetComponent<Rigidbody>())
                {
                    _performanceData.rigidbodyCount++;
                    AddComponentObject("Rigidbody", gameObject);
                }

                if (!gameObject.GetComponent<AudioSource>()) continue;
                _performanceData.audioSourceCount++;
                AddComponentObject("AudioSource", gameObject);
            }

            // 收集所有纹理并计算内存（避免重复计算）
            foreach (var material in uniqueMaterials)
            {
                if (!material) continue;
                var shader = material.shader;
                if (!shader) continue;
                for (var i = 0; i < ShaderUtil.GetPropertyCount(shader); i++)
                {
                    if (ShaderUtil.GetPropertyType(shader, i) != ShaderUtil.ShaderPropertyType.TexEnv) continue;
                    var texture = material.GetTexture(ShaderUtil.GetPropertyName(shader, i));
                    if (texture)
                    {
                        uniqueTextures.Add(texture);
                    }
                }
            }

            // 计算纹理内存（只计算一次，避免重复）
            foreach (var texture in uniqueTextures)
            {
                if (texture is Texture2D tex2D)
                {
                    _totalTextureMemory += EstimateTextureMemory(tex2D);
                }
            }

            _performanceData.meshCount = Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None).Length;
            _performanceData.materialCount = uniqueMaterials.Count;
            _performanceData.textureCount = uniqueTextures.Count;
            _performanceData.totalTriangles = _totalTriangles;
            _performanceData.totalVertices = _totalVertices;
            _performanceData.textureMemory = _totalTextureMemory;
            
            // 存储材质和纹理引用以便交互选择
            _allMaterials.AddRange(uniqueMaterials);
            _allTextures.AddRange(uniqueTextures);
            
            // 调试信息：错误检测完成
            if (_debugMode && _performanceData.errorObjectCount > 0)
            {
                Debug.Log($"[性能分析] 检查了 {checkedObjects} 个对象，发现 {_performanceData.errorObjectCount} 个错误对象");
            }
        }

        /// 检查全局光照设置
        private void CheckGlobalIlluminationSettings(GameObject gameObject, Renderer renderer)
        {
            var isContributeGI = false;
            var isReceiveGI = false;
            
            // 使用GameObjectUtility.GetStaticEditorFlags获取精确的静态标志信息
            #if UNITY_EDITOR
            try
            {
                // 在编辑器模式下，使用最精确的方法获取静态标志
                var flags = GameObjectUtility.GetStaticEditorFlags(gameObject);
                if ((flags & StaticEditorFlags.ContributeGI) != 0)
                {
                    isContributeGI = true;
                }
                if ((flags & StaticEditorFlags.ReflectionProbeStatic) != 0)
                {
                    isReceiveGI = true;
                }
            }
            catch (System.Exception ex)
            {
                // 如果获取静态标志失败，记录警告但不使用备用方法
                // 因为启发式方法可能不准确
                Debug.LogWarning($"获取对象 {gameObject.name} 的静态标志失败: {ex.Message}");
            }
            #endif
            
            // 记录ContributeGI对象（只有通过精确方法确认的）
            if (isContributeGI)
            {
                _contributeGIObjects.Add(gameObject);
                _performanceData.contributeGICount++;
                
                // 按类型分类
                var objectType = GetObjectType(gameObject);
                if (!_giObjectsByType.ContainsKey(objectType))
                    _giObjectsByType[objectType] = new List<GameObject>();
                _giObjectsByType[objectType].Add(gameObject);
                
                // 添加到组件对象以便选择
                AddComponentObject("ContributeGI", gameObject);
            }
            
            // 记录ReceiveGI对象（只有通过精确方法确认的）
            if (isReceiveGI)
            {
                _receiveGIObjects.Add(gameObject);
                AddComponentObject("ReceiveGI", gameObject);
            }
            
            // 检查静态批处理
            if (!gameObject.isStatic || renderer.allowOcclusionWhenDynamic != false) return;
            _staticBatchingObjects.Add(gameObject);
            AddComponentObject("StaticBatching", gameObject);
        }
        
        /// 检查错误对象
        private void CheckForErrorObjects(GameObject gameObject)
        {
            try
            {
                // 检查对象是否为 null 或已被销毁
                if (gameObject == null || gameObject.Equals(null))
                {
                    return;
                }
                
                // 检查 Missing Material
                CheckForMissingMaterial(gameObject);
                
                // 检查 Missing Script
                CheckForMissingScript(gameObject);
                
                // 检查是否有 Missing 组件（包括 SphereCollider）
                var components = gameObject.GetComponents<Component>();
                bool hasMissingComponent = false;
                
                for (int i = 0; i < components.Length; i++)
                {
                    var component = components[i];
                    
                    // 如果组件为 null，说明是 Missing 组件
                    if (component == null)
                    {
                        hasMissingComponent = true;
                        if (_debugMode)
                        {
                            Debug.LogWarning($"[错误检测] 对象 '{gameObject.name}' 在索引 {i} 处有 Missing 组件", gameObject);
                        }
                        continue;
                    }
                    
                    // 尝试创建 Editor 来触发 SerializedObjectNotCreatableException
                    // 这是 Unity Editor 在 Inspector 中绘制组件时使用的方法
                    try
                    {
                        var editor = UnityEditor.Editor.CreateEditor(component);
                        if (editor != null)
                        {
                            // 尝试访问 serializedObject，这会触发 SerializedObjectNotCreatableException
                            var so = editor.serializedObject;
                            // 如果能成功创建 serializedObject，说明组件没有严重错误
                            Object.DestroyImmediate(editor);
                        }
                    }
                    catch (System.Exception ex)
                    {
                        // 捕获 SerializedObjectNotCreatableException 或其他序列化错误
                        var exceptionType = ex.GetType().Name;
                        if (_debugMode)
                        {
                            Debug.LogWarning($"[错误检测] 对象 '{gameObject.name}' 的组件 '{component.GetType().Name}' 创建 Editor 失败: {exceptionType} - {ex.Message}", gameObject);
                        }
                        
                        if (exceptionType.Contains("SerializedObjectNotCreatableException") ||
                            (ex.Message.Contains("Object at index") && ex.Message.Contains("is null")))
                        {
                            RecordErrorObject(gameObject, "SerializedObjectNotCreatableException");
                            return;
                        }
                    }
                }
                
                // 如果发现 Missing 组件，记录错误
                if (hasMissingComponent)
                {
                    RecordErrorObject(gameObject, "MissingComponent");
                    return;
                }
            }
            catch (System.Exception ex)
            {
                // 捕获任何其他异常
                if (_debugMode)
                {
                    Debug.LogWarning($"[错误检测] 检查对象 '{gameObject.name}' 时发生错误: {ex.GetType().Name} - {ex.Message}", gameObject);
                }
            }
        }
        
        /// 检查 Missing Material
        private void CheckForMissingMaterial(GameObject gameObject)
        {
            var renderer = gameObject.GetComponent<Renderer>();
            if (renderer != null)
            {
                var materials = renderer.sharedMaterials;
                bool hasMissingMaterial = false;
                
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null)
                    {
                        hasMissingMaterial = true;
                        if (_debugMode)
                        {
                            Debug.LogWarning($"[错误检测] 对象 '{gameObject.name}' 在材质槽 {i} 处有 Missing Material", gameObject);
                        }
                    }
                }
                
                if (hasMissingMaterial)
                {
                    RecordErrorObject(gameObject, "MissingMaterial");
                }
            }
        }
        
        /// 检查 Missing Script
        private void CheckForMissingScript(GameObject gameObject)
        {
            var components = gameObject.GetComponents<Component>();
            bool hasMissingScript = false;
            
            foreach (var component in components)
            {
                // Missing Script 会显示为 null
                if (component == null)
                {
                    hasMissingScript = true;
                    break;
                }
            }
            
            if (hasMissingScript)
            {
                RecordErrorObject(gameObject, "MissingScript");
                if (_debugMode)
                {
                    Debug.LogWarning($"[错误检测] 对象 '{gameObject.name}' 有 Missing Script", gameObject);
                }
            }
        }
        
        /// 记录错误对象
        private void RecordErrorObject(GameObject gameObject, string errorType)
        {
            if (!_errorObjects.Contains(gameObject))
            {
                _errorObjects.Add(gameObject);
                _performanceData.errorObjectCount++;
                
                // 按错误类型分类
                if (!_errorObjectsByType.ContainsKey(errorType))
                    _errorObjectsByType[errorType] = new List<GameObject>();
                _errorObjectsByType[errorType].Add(gameObject);
                
                // 添加到组件对象以便选择
                AddComponentObject("Error", gameObject);
            }
        }

        /// 分析性能问题
        private void AnalyzePerformance()
        {
            // 检查灯光数量
            if (_performanceData.lightCount > 8)
            {
                _performanceWarnings.Add(new PerformanceWarning(
                    "灯光数量过多",
                    $"当前场景有 {_performanceData.lightCount} 个灯光，建议控制在8个以内以获得最佳性能",
                    PerformanceWarningLevel.Warning
                ));
            }

            // 检查粒子系统数量
            if (_performanceData.particleSystemCount > 20)
            {
                _performanceWarnings.Add(new PerformanceWarning(
                    "粒子系统过多",
                    $"当前场景有 {_performanceData.particleSystemCount} 个粒子系统，可能影响性能",
                    PerformanceWarningLevel.Warning
                ));
            }

            // 检查三角形数量
            if (_performanceData.totalTriangles > 1000000)
            {
                _performanceWarnings.Add(new PerformanceWarning(
                    "三角形数量过多",
                    $"当前场景有 {_performanceData.totalTriangles:N0} 个三角形，建议优化模型细节",
                    PerformanceWarningLevel.Warning
                ));
            }

            // 检查纹理内存
            if (_performanceData.textureMemory > 100 * 1024 * 1024) // 100MB
            {
                _performanceWarnings.Add(new PerformanceWarning(
                    "纹理内存占用过高",
                    $"纹理内存占用: {FormatMemorySize(_performanceData.textureMemory)}，建议压缩纹理",
                    PerformanceWarningLevel.Warning
                ));
            }

            // 检查材质数量
            if (_performanceData.materialCount > 100)
            {
                _performanceWarnings.Add(new PerformanceWarning(
                    "材质数量过多",
                    $"当前场景有 {_performanceData.materialCount} 个材质，建议合并材质批次",
                    PerformanceWarningLevel.Info
                ));
            }

            // 检查全局光照贡献对象数量
            if (_performanceData.contributeGICount > 50)
            {
                _performanceWarnings.Add(new PerformanceWarning(
                    "全局光照贡献对象过多",
                    $"当前场景有 {_performanceData.contributeGICount} 个对象开启了ContributeGlobalIllumination，可能影响光照烘焙性能",
                    PerformanceWarningLevel.Warning
                ));
            }
            
            // 检查错误对象（包括 Missing Material 和 Missing Script）
            if (_performanceData.errorObjectCount > 0)
            {
                // 统计各类错误数量
                int missingMaterialCount = _errorObjectsByType.ContainsKey("MissingMaterial") ? _errorObjectsByType["MissingMaterial"].Count : 0;
                int missingScriptCount = _errorObjectsByType.ContainsKey("MissingScript") ? _errorObjectsByType["MissingScript"].Count : 0;
                int otherErrorCount = _performanceData.errorObjectCount - missingMaterialCount - missingScriptCount;
                
                StringBuilder errorMessage = new StringBuilder();
                errorMessage.Append($"发现 {_performanceData.errorObjectCount} 个错误对象");
                
                List<string> errorDetails = new List<string>();
                if (missingMaterialCount > 0) errorDetails.Add($"{missingMaterialCount}个缺材质");
                if (missingScriptCount > 0) errorDetails.Add($"{missingScriptCount}个缺脚本");
                if (otherErrorCount > 0) errorDetails.Add($"{otherErrorCount}个其他错误");
                
                if (errorDetails.Count > 0)
                {
                    errorMessage.Append($"（{string.Join("、", errorDetails)}）");
                }
                
                errorMessage.Append("，可能导致运行时错误或显示异常");
                
                _performanceWarnings.Add(new PerformanceWarning(
                    "场景中存在错误对象",
                    errorMessage.ToString(),
                    PerformanceWarningLevel.Critical
                ));
            }
        }

        /// 绘制场景信息部分
        private void DrawSceneInfoSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            EditorGUILayout.BeginVertical(areaStyle);
            // EditorGUILayout.LabelField("场景基本信息", subheadingStyle);
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("场景名称:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, normalStyle);
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("总对象数:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(_performanceData.totalObjects.ToString("N0"), normalStyle);
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("更新时间:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(System.DateTime.Now.ToString("HH:mm:ss"), normalStyle);
            EditorGUILayout.EndHorizontal();

            var renderPipeline = "内置渲染管线";
            #if UNITY_2019_3_OR_NEWER
            try
            {
                // 安全地获取渲染管线信息，避免访问可能引起断言失败的对象
                var currentPipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                if (currentPipeline && !currentPipeline.Equals(null))
                {
                    renderPipeline = currentPipeline.GetType().Name;
                }
            }
            catch (System.Exception)
            {
                // 如果获取渲染管线信息失败，保持默认值
                renderPipeline = "内置渲染管线";
            }
            #endif
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("渲染管线:", normalStyle, GUILayout.Width(80));
            GUI.contentColor = Color.yellow;
            EditorGUILayout.LabelField(renderPipeline, normalStyle);
            GUI.contentColor = Color.white;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("目标帧率:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(Application.targetFrameRate == -1 ? "无限制" : Application.targetFrameRate.ToString(), normalStyle);
            EditorGUILayout.EndHorizontal();

            // 重要资源占比（模型 / 贴图 / 动画 / 音频 / 视频 / 场景 / 光照数据 / 配置数据）
            DrawResourceCategorySection(subheadingStyle, normalStyle, contentWidth);

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        /// 绘制「重要资源占比」区块（模型 / 贴图 / 动画 / 音频 / 视频 / 场景 / 光照数据 / 配置数据）
        /// 样式参考 VicToolsWindow 的「代码量」：汇总行 + 比例条 + 图例（色点 + 名称 + 百分比）
        private void DrawResourceCategorySection(GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("重要资源占比", subheadingStyle);

            // 色点点击：延迟到重绘阶段打开该类别的资源清单窗口
            if (_pendingCategoryWindow != null && Event.current.type == EventType.Repaint)
            {
                var pendingStat = _pendingCategoryWindow;
                _pendingCategoryWindow = null;
                OpenResourceCategoryListWindow(pendingStat);
            }

            // 工程资源变更（导入 / 删除 mp4、wav 等）后自动触发统计刷新
            if (ScenePerformanceAnalyzerAssetWatcher.HasChanges)
            {
                ScenePerformanceAnalyzerAssetWatcher.ConsumeChanges();
                _resourceCategoryDirty = true;
                _resourceCategoryForceRefresh = true;
                InvalidateResourceCategoryDependencyCache();
            }

            if (_resourceCategoryForceRefresh ||
                (_resourceCategoryDirty && (_lastResourceCollectTime <= 0 ||
                                           EditorApplication.timeSinceStartup - _lastResourceCollectTime >= 0.5)))
            {
                CollectResourceCategoryStats();
                _resourceCategoryDirty = false;
                _resourceCategoryForceRefresh = false;
                _lastResourceCollectTime = EditorApplication.timeSinceStartup;
            }

            if (_resourceCategoryStats.Count == 0)
            {
                EditorGUILayout.HelpBox("工程内未找到占用体积的模型 / 贴图 / 音频 / 视频资源。", MessageType.Info);
                return;
            }

            long totalSize = 0;
            int totalCount = 0;
            foreach (var stat in _resourceCategoryStats)
            {
                if (stat.size <= 0) continue;
                totalSize += stat.size;
                totalCount += stat.count;
            }

            // 汇总行：资源项数 + 总体积 + 手动刷新按钮
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField($"工程资源 · {totalCount} 项 · {FormatBytes(totalSize)}(源文件)", normalStyle, GUILayout.Width(260));
            GUILayout.FlexibleSpace();

            // 刷新按钮：内置图标可能取不到，回退到文字，保证按钮可见可点
            var refreshContent = EditorGUIUtility.IconContent("Profiler.Memory");
            if (refreshContent.image == null) refreshContent = EditorGUIUtility.IconContent("Refresh");
            bool refreshHasIcon = refreshContent.image != null;
            if (!refreshHasIcon) refreshContent = new GUIContent("刷新");

            var refreshStyle = new GUIStyle(GUIStyle.none)
            {
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(4, 4, 2, 2)
            };
            if (GUILayout.Button(new GUIContent(refreshContent.image, "重新统计重要资源占比"), refreshStyle,
                    GUILayout.Width(refreshHasIcon ? 26f : 44f), GUILayout.Height(20)))
            {
                _resourceCategoryDirty = true;
                _resourceCategoryForceRefresh = true;
                InvalidateResourceCategoryDependencyCache();
                Parent?.Repaint();
            }
            EditorGUILayout.EndHorizontal();

            DrawResourceCategoryRatioBar(totalSize);
            DrawResourceCategoryLegend(totalSize, contentWidth);

            // 统计口径说明
            var hintStyle = new GUIStyle(EditorStyles.miniLabel != null ? EditorStyles.miniLabel : EditorStyles.label);
            hintStyle.normal.textColor = EditorGUIUtility.isProSkin
                ? new Color(0.65f, 0.65f, 0.68f)
                : new Color(0.35f, 0.35f, 0.35f);
            EditorGUILayout.LabelField("口径：工程内同类型资源去重统计（体积按源文件大小），括号内为当前已加载场景的引用数；点击色点可查看该类资源清单", hintStyle);
        }

        /// 绘制重要资源比例条（各类别按占用体积占比着色）
        private void DrawResourceCategoryRatioBar(long totalSize)
        {
            var barRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.Height(12), GUILayout.ExpandWidth(true));

            // 轨道底色（未被资源占满时可见）
            EditorGUI.DrawRect(barRect, new Color(0.22f, 0.22f, 0.24f));
            if (totalSize <= 0) return;

            float x = barRect.x;
            foreach (var stat in _resourceCategoryStats)
            {
                float width = barRect.width * (stat.size / (float)totalSize);
                if (width <= 0f) continue;
                EditorGUI.DrawRect(new Rect(x, barRect.y, width, barRect.height), stat.color);
                x += width;
            }
        }

        /// 绘制重要资源图例（色点 + 名称 + 百分比 + 体积/数量，超出宽度自动换行）
        private void DrawResourceCategoryLegend(long totalSize, float contentWidth)
        {
            var labelStyle = new GUIStyle(EditorStyles.miniLabel != null ? EditorStyles.miniLabel : EditorStyles.label);
            labelStyle.normal.textColor = EditorGUIUtility.isProSkin
                ? new Color(0.78f, 0.78f, 0.80f)
                : new Color(0.25f, 0.25f, 0.25f);

            const float dotSize = 8f;
            const float lineHeight = 18f;
            const float itemSpacing = 16f;

            // 占比归零的类别不展示（色点 + 名称等一律跳过）
            var visibleStats = new List<ResourceCategoryStat>();
            foreach (var stat in _resourceCategoryStats)
            {
                if (stat.size <= 0) continue;
                visibleStats.Add(stat);
            }
            if (visibleStats.Count == 0) return;

            // 计算每项的文本内容与宽度
            var contents = new GUIContent[visibleStats.Count];
            var itemWidths = new float[visibleStats.Count];
            float totalWidth = 0f;
            for (int i = 0; i < visibleStats.Count; i++)
            {
                var stat = visibleStats[i];
                float percent = totalSize > 0 ? stat.size * 100f / totalSize : 0f;
                contents[i] = new GUIContent($"{stat.name} {percent:F2}% · {FormatBytes(stat.size)} · {stat.count} 项（引用 {stat.sceneRefCount}）");
                itemWidths[i] = dotSize + 5f + labelStyle.CalcSize(contents[i]).x + itemSpacing;
                totalWidth += itemWidths[i];
            }

            // 面板位于 ScrollView 内，可用宽度按区块宽度估算
            float availableWidth = Mathf.Max(140f, contentWidth - 46f);
            int rowCount = Mathf.Max(1, Mathf.CeilToInt(totalWidth / availableWidth));
            var areaRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.Height(rowCount * lineHeight), GUILayout.ExpandWidth(true));

            float x = areaRect.x;
            float y = areaRect.y;
            for (int i = 0; i < visibleStats.Count; i++)
            {
                // 超出右边界则换行
                if (x > areaRect.x && x + itemWidths[i] > areaRect.xMax)
                {
                    x = areaRect.x;
                    y += lineHeight;
                }

                // 色点（可点击：打开该类别的资源清单窗口）
                var dotRect = new Rect(x, y + (lineHeight - dotSize) * 0.5f, dotSize, dotSize);
                var hotRect = new Rect(x - 3f, y, dotSize + 6f, lineHeight);
                bool hovered = hotRect.Contains(Event.current.mousePosition);
                if (hovered) EditorGUIUtility.AddCursorRect(hotRect, MouseCursor.Link);

                var prevColor = GUI.color;
                GUI.color = visibleStats[i].color;
                // 悬停时放大圆点，提示可点击
                var drawRect = hovered
                    ? new Rect(dotRect.x - 2f, dotRect.y - 2f, dotRect.width + 4f, dotRect.height + 4f)
                    : dotRect;
                GUI.DrawTexture(drawRect, GetResourceCategoryDotTexture());
                GUI.color = prevColor;

                // 点击色点：记录待打开的类别，在下一次重绘时打开清单窗口（避免在事件处理中直接开窗）
                if (hovered && Event.current.type == EventType.MouseDown)
                {
                    _pendingCategoryWindow = visibleStats[i];
                    Event.current.Use();
                    Parent?.Repaint();
                }

                // 名称 + 百分比 + 体积/数量
                var textRect = new Rect(x + dotSize + 5f, y, itemWidths[i], lineHeight);
                GUI.Label(textRect, contents[i], labelStyle);

                x += itemWidths[i];
            }
        }

        // 打开指定类别的资源清单窗口（共用 Vic.Editor.VicToolsListConfirmWindow）
        // 清单支持【定位】（Ping 到 Project）与【添加】（加入资源箱）
        private void OpenResourceCategoryListWindow(ResourceCategoryStat stat)
        {
            if (stat == null || stat.paths == null || stat.paths.Count == 0) return;

            var sizeMap = GetAssetFileSizeMap(stat.paths);

            // 清单行数据：同时取源文件体积与引擎运行时内存（后者与 Inspector 的 Size 同口径）
            var rows = new List<ResourceListRow>();
            foreach (var path in stat.paths)
            {
                long fileSize = sizeMap.TryGetValue(path, out var value) ? value : 0;
                rows.Add(new ResourceListRow
                {
                    path = path,
                    asset = LoadMainAssetSafe(path),
                    fileSize = fileSize,
                    memorySize = GetAssetRuntimeMemorySize(path),
                });
            }

            // 按有效体积降序：内存优先，取不到内存时回退源文件体积
            rows.Sort((a, b) => GetEffectiveSize(b).CompareTo(GetEffectiveSize(a)));

            // 清单项：文本 = 路径 + 体积（内存 / 源文件）；Target = 资源资产（供【定位】与【添加】使用）
            // 被当前已加载场景引用的资源，文本标为蓝色，便于快速识别已占用资源
            var sceneDependencyPaths = CollectLoadedSceneDependencyPaths();
            var items = new List<VicToolsListConfirmWindow.Item>();
            var pendingAssets = new List<Object>();
            foreach (var row in rows)
            {
                bool sceneReferenced = !string.IsNullOrEmpty(row.path) && sceneDependencyPaths.Contains(row.path);
                bool inResourceBox = row.asset && IsAssetInResourceBox(row.asset);
                items.Add(new VicToolsListConfirmWindow.Item(BuildResourceRowText(row), row.asset,
                    sceneReferenced ? SceneReferencedTextColor : (Color?)null, sceneReferenced, inResourceBox));
                if (row.asset && !inResourceBox) pendingAssets.Add(row.asset);
            }

            // 共用窗口（Vic.Editor.VicToolsListConfirmWindow）：非模态，用户确认后才写入资源箱
            // onAddSingle 非 null 时窗口才会渲染每行的【添加】按钮，故这里始终传入
            VicToolsListConfirmWindow.Show(
                $"重要资源占比 · {stat.name}",
                BuildResourceCategorySummary(stat, pendingAssets.Count),
                items,
                () => AddAssetsToResourceBox(stat, pendingAssets),
                $"确定添加（{pendingAssets.Count}）",
                () => Debug.Log($"[PerformanceAnalyzer] 已取消添加{stat.name}资源"),
                obj => AddSingleAssetToResourceBox(obj, pendingAssets),
                () => new VicToolsListConfirmWindow.DynamicState
                {
                    Summary = BuildResourceCategorySummary(stat, pendingAssets.Count),
                    ConfirmButtonText = $"确定添加（{pendingAssets.Count}）",
                    ConfirmDisabled = pendingAssets.Count <= 0,
                },
                () => ShouldConfirmBatchAdd(stat, pendingAssets.Count),
                objs => AddReferencedAssetsToResourceBox(objs));
        }

        // 安全加载资源主资产（供清单行【定位】/【添加】使用）
        // 光照数据资产（.lighting）一旦经 AssetDatabase 实例化，Unity 内部会解析其烘焙版本号，
        // 版本不匹配时直接报 "Invalid version provided - release type(a|b|f|p|x) or end of string expected"，
        // 且该报错不是托管异常、无法用 try/catch 拦下，只能对这类资源不加载对象
        private static Object LoadMainAssetSafe(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path.EndsWith(".lighting", System.StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                return AssetDatabase.LoadMainAssetAtPath(path);
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        // 取资源在引擎中的运行时内存占用（与 Inspector 的 Size 同口径）
        // 模型等复合资源按路径下所有子资源累加（网格 + 贴图 + 材质）
        private static long GetAssetRuntimeMemorySize(string path)
        {
            if (string.IsNullOrEmpty(path)) return 0;
            // 场景资产（.unity）：加载后属于场景对象，读取其内存会触发
            // "Do not use ReadObjectThreaded on scene objects!"，这里直接跳过，改用源文件体积口径
            if (path.EndsWith(".unity", System.StringComparison.OrdinalIgnoreCase)) return 0;
            // 光照数据资产（.lighting）：加载会触发 Unity 内部版本解析报错
            // "Invalid version provided - release type(a|b|f|p|x) or end of string expected"，
            // 这里直接跳过，改用源文件体积口径
            if (path.EndsWith(".lighting", System.StringComparison.OrdinalIgnoreCase)) return 0;

            long total = 0;
            try
            {
                var assets = AssetDatabase.LoadAllAssetsAtPath(path);
                foreach (var asset in assets)
                {
                    if (!asset) continue;
                    // 兜底：光照数据资产不参与运行时内存统计
                    if (asset is UnityEditor.LightingDataAsset) continue;
                    total += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(asset);
                }
            }
            catch (System.Exception)
            {
                // 读取失败按 0 处理，不影响清单展示
            }
            return total;
        }

        // 行的有效体积：内存优先，取不到时回退源文件体积
        private static long GetEffectiveSize(ResourceListRow row)
        {
            if (row == null) return 0;
            return row.memorySize > 0 ? row.memorySize : row.fileSize;
        }

        // 组装清单行的显示文本：内存占用与源文件体积并列，避免与 Inspector 数值混淆
        private static string BuildResourceRowText(ResourceListRow row)
        {
            // 对象未能加载（如光照数据资产）的行标注一下，避免用户误以为按钮失效
            string note = row.asset == null ? "  [无法加载对象]" : string.Empty;
            if (row.memorySize > 0)
            {
                return $"{row.path}  ({FormatBytes(row.memorySize)} 内存 / 源文件 {FormatBytes(row.fileSize)}){note}";
            }
            return $"{row.path}  ({FormatBytes(row.fileSize)} 源文件){note}";
        }

        // 组装资源清单窗口的概要文字
        private static string BuildResourceCategorySummary(ResourceCategoryStat stat, int pendingCount)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{stat.name}：共 {stat.count} 项 / {FormatBytes(stat.size)}（占比按源文件体积统计）");
            sb.AppendLine($"其中当前已加载场景已引用 {stat.sceneRefCount} 项；待添加 {pendingCount} 项");
            sb.Append("行内体积为「引擎内存占用 / 源文件体积」：内存口径与 Inspector 的 Size 一致，源文件口径为磁盘占用。");
            sb.Append("蓝色文本表示该资源已被当前已加载场景引用。");
            sb.Append("行末【定位】可在 Project 中定位资源，【添加】可单独加入资源箱。");
            sb.Append($"待添加超过 {ResourceBoxBatchConfirmThreshold} 项时，点击【确定添加】会再弹一次数量确认。");
            return sb.ToString();
        }

        // 单个资源加入资源箱（清单行末【添加】按钮）
        private static bool AddSingleAssetToResourceBox(Object obj, List<Object> pendingAssets)
        {
            if (!obj) return false;
            var scenesTools = GetScenesToolsOrOpen();
            if (scenesTools == null)
            {
                Debug.LogWarning("[PerformanceAnalyzer] 场景工具未打开，无法添加到资源箱");
                return false;
            }
            bool ok = scenesTools.AddObjectToResourceBox(obj);
            if (ok && pendingAssets != null) pendingAssets.Remove(obj);
            return ok;
        }

        // 批量加入资源箱前的一次性确认：待添加数量超过阈值时弹确认框
        // 返回 true = 继续添加；返回 false = 取消（清单窗口保留，可继续逐项处理）
        private static bool ShouldConfirmBatchAdd(ResourceCategoryStat stat, int pendingCount)
        {
            if (pendingCount <= ResourceBoxBatchConfirmThreshold) return true;

            string category = stat != null ? stat.name : "重要";
            bool confirmed = EditorUtility.DisplayDialog(
                "确认批量添加到资源箱",
                $"即将向资源箱添加 {pendingCount} 项{category}资源（已超过 {ResourceBoxBatchConfirmThreshold} 项）。\n" +
                "资源箱是工具的对象工作清单，不会改变打包内容，请确认数量无误。",
                "确定添加",
                "取消");
            if (!confirmed)
            {
                Debug.Log($"[PerformanceAnalyzer] 已取消批量添加{category}资源（{pendingCount} 项）");
            }
            return confirmed;
        }

        // 批量加入资源箱（清单窗口【确定添加】按钮）
        private static void AddAssetsToResourceBox(ResourceCategoryStat stat, List<Object> pendingAssets)
        {
            var scenesTools = GetScenesToolsOrOpen();
            if (scenesTools == null)
            {
                Debug.LogWarning("[PerformanceAnalyzer] 场景工具未打开，无法添加到资源箱");
                return;
            }

            int added = 0;
            int skipped = 0;
            if (pendingAssets != null)
            {
                foreach (var asset in pendingAssets)
                {
                    if (!asset) continue;
                    if (scenesTools.AddObjectToResourceBox(asset)) added++;
                    else skipped++;
                }
                pendingAssets.Clear();
            }
            Debug.Log($"[PerformanceAnalyzer] 已将{stat.name}资源 {added} 项添加到资源箱" +
                      (skipped > 0 ? $"，跳过 {skipped} 项（已在资源箱中）" : ""));
        }

        // 一键添加清单中的引用对象到资源箱（清单窗口蓝色【添加引用对象】按钮）
        private static bool AddReferencedAssetsToResourceBox(Object[] assets)
        {
            if (assets == null || assets.Length == 0)
            {
                Debug.LogWarning("[PerformanceAnalyzer] 当前列表中没有引用对象可添加");
                return false;
            }
            var scenesTools = GetScenesToolsOrOpen();
            if (scenesTools == null)
            {
                Debug.LogWarning("[PerformanceAnalyzer] 场景工具未打开，无法添加到资源箱");
                return false;
            }

            int added = 0;
            int skipped = 0;
            foreach (var asset in assets)
            {
                if (!asset) continue;
                if (scenesTools.AddObjectToResourceBox(asset)) added++;
                else skipped++;
            }
            Debug.Log($"[PerformanceAnalyzer] 已将引用对象 {added} 项添加到资源箱" +
                      (skipped > 0 ? $"，跳过 {skipped} 项（已在资源箱中）" : ""));
            return added > 0;
        }

        // 查询资源是否已在资源箱中（依赖场景工具实例）
        private static bool IsAssetInResourceBox(Object obj)
        {
            if (!obj) return false;
            var scenesTools = ScenesTools.ActiveInstance;
            return scenesTools != null && scenesTools.IsInResourceBox(obj);
        }

        // 取场景工具实例；尚未打开时自动打开【场景工具】独立窗口（OnEnable 同步创建实例并注册）
        private static ScenesTools GetScenesToolsOrOpen()
        {
            if (ScenesTools.ActiveInstance != null) return ScenesTools.ActiveInstance;
            try
            {
                var window = EditorWindow.GetWindow<WinScenesTools>("场景工具");
                if (window != null)
                {
                    window.minSize = new Vector2(490, 562);
                    window.maxSize = new Vector2(1680, 1832);
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[PerformanceAnalyzer] 打开场景工具失败：{ex.Message}");
            }
            return ScenesTools.ActiveInstance;
        }

        /// 收集重要资源（模型 / 贴图 / 音频 / 视频）并按类别统计占用体积。
        /// 统计口径：工程内同类型资源全量（去重）+ 当前场景引用数；
        /// 因此仅把 mp4 / wav 导入工程（即使尚未挂到场景对象）也能体现在占比中。
        private void CollectResourceCategoryStats()
        {
            _resourceCategoryStats.Clear();

            // 场景中被引用的资源（用于统计「场景引用数」以及内置资源兜底体积）
            var sceneModelPaths = new HashSet<string>();
            var sceneTexturePaths = new HashSet<string>();
            var sceneAudioPaths = new HashSet<string>();
            var sceneVideoPaths = new HashSet<string>();
            var meshFallback = new List<Mesh>();
            var audioFallback = new List<AudioClip>();
            var videoFallback = new List<VideoClip>();

            foreach (var gameObject in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (!gameObject) continue;

                // 模型：MeshFilter / SkinnedMeshRenderer
                var meshFilter = gameObject.GetComponent<MeshFilter>();
                if (meshFilter && meshFilter.sharedMesh)
                {
                    if (!AddAssetPath(sceneModelPaths, meshFilter.sharedMesh)) meshFallback.Add(meshFilter.sharedMesh);
                }

                var skinnedRenderer = gameObject.GetComponent<SkinnedMeshRenderer>();
                if (skinnedRenderer && skinnedRenderer.sharedMesh)
                {
                    if (!AddAssetPath(sceneModelPaths, skinnedRenderer.sharedMesh)) meshFallback.Add(skinnedRenderer.sharedMesh);
                }

                // 贴图：材质上引用的纹理
                var renderer = gameObject.GetComponent<Renderer>();
                if (renderer)
                {
                    foreach (var material in renderer.sharedMaterials)
                    {
                        if (!material) continue;
                        var shader = material.shader;
                        if (!shader) continue;
                        for (var i = 0; i < ShaderUtil.GetPropertyCount(shader); i++)
                        {
                            if (ShaderUtil.GetPropertyType(shader, i) != ShaderUtil.ShaderPropertyType.TexEnv) continue;
                            var texture = material.GetTexture(ShaderUtil.GetPropertyName(shader, i));
                            if (!texture) continue;
                            AddAssetPath(sceneTexturePaths, texture);
                        }
                    }
                }

                // 音频：AudioSource
                var audioSource = gameObject.GetComponent<AudioSource>();
                if (audioSource && audioSource.clip)
                {
                    if (!AddAssetPath(sceneAudioPaths, audioSource.clip)) audioFallback.Add(audioSource.clip);
                }

                // 视频：VideoPlayer
                var videoPlayer = gameObject.GetComponent<VideoPlayer>();
                if (videoPlayer && videoPlayer.clip)
                {
                    if (!AddAssetPath(sceneVideoPaths, videoPlayer.clip)) videoFallback.Add(videoPlayer.clip);
                }
            }

            // 工程内同类型资源（与场景引用结果合并去重）
            var projectModelPaths = CollectProjectAssetPaths("t:Mesh");
            // 贴图口径放宽为 t:Texture：除 Texture2D 外还包含 Cubemap / Texture3D / Texture2DArray 等
            var projectTexturePaths = CollectProjectAssetPaths("t:Texture");
            var projectAnimationPaths = CollectProjectAssetPaths("t:AnimationClip");
            var projectAudioPaths = CollectProjectAssetPaths("t:AudioClip");
            var projectVideoPaths = CollectProjectAssetPaths("t:VideoClip");
            var projectScenePaths = CollectProjectAssetPaths("t:Scene");
            var projectLightingPaths = CollectProjectAssetPaths("t:LightingDataAsset");
            var projectConfigPaths = CollectProjectAssetPaths("t:ScriptableObject");

            // 动画与模型可能同源（fbx 内同时含网格与动画）：剔除与模型类重复的路径，避免占比重复计算
            projectAnimationPaths.ExceptWith(projectModelPaths);
            // 贴图同理：少数 .asset 内同时嵌有网格与贴图，模型类已计入该文件体积，此处不再重复计
            projectTexturePaths.ExceptWith(projectModelPaths);
            // 配置数据与光照数据可能落在同一 .asset 上：已被光照数据类计入的不再重复计
            projectConfigPaths.ExceptWith(projectLightingPaths);

            // 已加载场景的依赖集合：用于统计各类别「被场景引用」的数量（能覆盖材质 / 预制体等间接引用）
            var sceneDependencyPaths = CollectLoadedSceneDependencyPaths();

            // 配色：按色相均匀铺开（红-橙-黄绿-绿-青-蓝-紫），相邻类别色相间隔 >= 40°，
            // 便于比例条并排与图例色点区分；配置数据用低饱和灰蓝，与彩色类别天然区分
            AddResourceCategoryStat("模型", new Color(0.20f, 0.44f, 0.94f), projectModelPaths, sceneModelPaths,
                GetRuntimeMemorySize(meshFallback));
            AddResourceCategoryStat("贴图", new Color(0.16f, 0.74f, 0.34f), projectTexturePaths, sceneTexturePaths, 0);
            AddResourceCategoryStat("动画", new Color(0.72f, 0.80f, 0.16f), projectAnimationPaths, null, 0, -1,
                sceneDependencyPaths);
            AddResourceCategoryStat("音频", new Color(0.95f, 0.58f, 0.12f), projectAudioPaths, sceneAudioPaths,
                GetRuntimeMemorySize(audioFallback));
            AddResourceCategoryStat("视频", new Color(0.66f, 0.36f, 0.92f), projectVideoPaths, sceneVideoPaths,
                GetRuntimeMemorySize(videoFallback));
            AddResourceCategoryStat("场景", new Color(0.10f, 0.74f, 0.78f), projectScenePaths, null, 0,
                GetLoadedSceneCount());
            AddResourceCategoryStat("光照数据", new Color(0.90f, 0.30f, 0.26f), projectLightingPaths, null, 0, -1,
                sceneDependencyPaths);
            AddResourceCategoryStat("配置数据", new Color(0.66f, 0.68f, 0.72f), projectConfigPaths, null, 0, -1,
                sceneDependencyPaths);

            // 按体积降序，图例顺序与比例条一致
            _resourceCategoryStats.Sort((a, b) => b.size.CompareTo(a.size));
        }

        // 收集已加载场景的依赖资产集合（含场景自身），用于统计各类别「被场景引用」的数量
        // 场景集合未变化时复用缓存（GetDependencies 开销大，而面板每 2 秒刷新一次）
        private HashSet<string> CollectLoadedSceneDependencyPaths()
        {
            var scenePaths = new List<string>();
            try
            {
                int sceneCount = UnityEngine.SceneManagement.SceneManager.sceneCount;
                for (int i = 0; i < sceneCount; i++)
                {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    if (string.IsNullOrEmpty(scene.path)) continue;
                    scenePaths.Add(scene.path);
                }
            }
            catch (System.Exception)
            {
                return new HashSet<string>();
            }

            scenePaths.Sort();
            string cacheKey = string.Join("|", scenePaths);
            if (_sceneDependencyCache != null && cacheKey == _sceneDependencyCacheKey) return _sceneDependencyCache;

            var result = new HashSet<string>();
            foreach (var path in scenePaths)
            {
                result.Add(path);
                try
                {
                    foreach (var dep in AssetDatabase.GetDependencies(path, true))
                    {
                        if (!string.IsNullOrEmpty(dep)) result.Add(dep);
                    }
                }
                catch (System.Exception)
                {
                    // 单个场景依赖收集失败时跳过，不影响其它场景
                }
            }

            _sceneDependencyCacheKey = cacheKey;
            _sceneDependencyCache = result;
            return result;
        }

        // 清除已加载场景依赖集合缓存（层级 / 资产变化后依赖关系可能已改变）
        private void InvalidateResourceCategoryDependencyCache()
        {
            _sceneDependencyCacheKey = null;
            _sceneDependencyCache = null;
        }

        // 已加载且带工程内路径的场景数量（作为「场景」类别的场景引用数）
        private static int GetLoadedSceneCount()
        {
            int count = 0;
            try
            {
                int sceneCount = UnityEngine.SceneManagement.SceneManager.sceneCount;
                for (int i = 0; i < sceneCount; i++)
                {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (scene.IsValid() && scene.isLoaded && !string.IsNullOrEmpty(scene.path)) count++;
                }
            }
            catch (System.Exception)
            {
                // 统计失败按 0 处理
            }
            return count;
        }

        /// 收集工程内指定类型的全部资源路径（仅统计 Assets 目录，排除 Packages 内置资源）
        private static HashSet<string> CollectProjectAssetPaths(string searchFilter)
        {
            var paths = new HashSet<string>();
            try
            {
                foreach (var guid in AssetDatabase.FindAssets(searchFilter))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!path.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase)) continue;
                    paths.Add(path);
                }
            }
            catch (System.Exception)
            {
                // 资源索引异常时忽略，保证面板不报错
            }
            return paths;
        }

        /// 记录一个资源类别（工程内资源与场景引用合并去重）。
        /// 体积为 0（占比归零）的类别不参与统计，界面上不显示色点与名称。
        /// 场景引用数取值优先级：sceneRefCountOverride（>=0）→ 场景依赖集合交集 → scenePaths 数量。
        private void AddResourceCategoryStat(string name, Color color, HashSet<string> projectPaths,
            HashSet<string> scenePaths, long fallbackSize, int sceneRefCountOverride = -1,
            HashSet<string> sceneDependencyPaths = null)
        {
            var allPaths = new HashSet<string>(projectPaths);
            if (scenePaths != null) allPaths.UnionWith(scenePaths);
            if (allPaths.Count <= 0 && fallbackSize <= 0) return;

            // 逐个文件取源文件体积（同时用于清单窗口显示与按体积排序）
            var sizeMap = GetAssetFileSizeMap(allPaths);
            long size = fallbackSize;
            foreach (var kv in sizeMap) size += kv.Value;
            if (size <= 0) return;

            // 场景引用数
            int sceneRefCount;
            if (sceneRefCountOverride >= 0)
            {
                sceneRefCount = sceneRefCountOverride;
            }
            else if (sceneDependencyPaths != null)
            {
                sceneRefCount = 0;
                foreach (var path in allPaths)
                {
                    if (sceneDependencyPaths.Contains(path)) sceneRefCount++;
                }
            }
            else
            {
                sceneRefCount = scenePaths != null ? scenePaths.Count : 0;
            }

            // 按体积降序，便于在清单窗口里优先看到大文件
            var orderedPaths = new List<string>(allPaths);
            orderedPaths.Sort((a, b) => sizeMap[b].CompareTo(sizeMap[a]));

            _resourceCategoryStats.Add(new ResourceCategoryStat(name, color, allPaths.Count, size, sceneRefCount,
                orderedPaths));
        }

        // 批量取资源源文件体积（路径 → 字节数）
        private static Dictionary<string, long> GetAssetFileSizeMap(IEnumerable<string> assetPaths)
        {
            var result = new Dictionary<string, long>();
            string projectRoot = GetProjectRootPath();
            foreach (var path in assetPaths)
            {
                if (string.IsNullOrEmpty(path)) continue;
                if (result.ContainsKey(path)) continue;
                try
                {
                    var fileInfo = new FileInfo(path);
                    // 相对路径基于当前工作目录解析失败时，改用工程根目录拼接
                    if (!fileInfo.Exists && !string.IsNullOrEmpty(projectRoot))
                    {
                        fileInfo = new FileInfo(Path.Combine(projectRoot, path));
                    }
                    result[path] = fileInfo.Exists ? fileInfo.Length : 0;
                }
                catch (System.Exception)
                {
                    // 读取失败的文件按 0 体积处理，不影响整体统计
                    result[path] = 0;
                }
            }
            return result;
        }

        /// 尝试把资源登记到路径集合（返回 false 表示没有工程内路径，需要走内存统计兜底）
        private static bool AddAssetPath(HashSet<string> assetPaths, Object asset)
        {
            var path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return false;
            assetPaths.Add(path);
            return true;
        }

        /// 获取工程根目录（Assets 的上一级），失败时返回 null
        private static string GetProjectRootPath()
        {
            try
            {
                var assetsDirectory = new DirectoryInfo(Application.dataPath);
                return assetsDirectory.Parent?.FullName;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        /// 统计无工程内路径资源（内置资源 / 运行时生成）的内存占用
        private static long GetRuntimeMemorySize(IEnumerable<Object> assets)
        {
            long total = 0;
            foreach (var asset in assets)
            {
                if (!asset) continue;
                total += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(asset);
            }
            return total;
        }

        /// 字节数转可读体积文本
        private static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            const double kb = 1024d;
            const double mb = kb * 1024d;
            const double gb = mb * 1024d;
            if (bytes >= gb) return $"{bytes / gb:F2} GB";
            if (bytes >= mb) return $"{bytes / mb:F2} MB";
            if (bytes >= kb) return $"{bytes / kb:F1} KB";
            return $"{bytes} B";
        }

        /// 获取图例色点贴图（抗锯齿圆形，懒创建并缓存）
        private static Texture2D GetResourceCategoryDotTexture()
        {
            if (_resourceCategoryDotTexture != null) return _resourceCategoryDotTexture;

            const int size = 32;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color32[size * size];
            float radius = size * 0.5f - 1f;
            float center = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - center;
                    float dy = y + 0.5f - center;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(radius - distance + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            _resourceCategoryDotTexture = texture;
            return _resourceCategoryDotTexture;
        }

        /// 绘制渲染管线信息部分
        private void DrawRenderPipelineSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            EditorGUILayout.BeginVertical(areaStyle);
            // EditorGUILayout.LabelField("渲染管线信息", subheadingStyle);
            
            string renderPipeline = "内置渲染管线";
            #if UNITY_2019_3_OR_NEWER
            try
            {
                // 安全地获取渲染管线信息，避免访问可能引起断言失败的对象
                var currentPipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                if (currentPipeline != null && !currentPipeline.Equals(null))
                {
                    renderPipeline = currentPipeline.GetType().Name;
                }
            }
            catch (System.Exception)
            {
                // 如果获取渲染管线信息失败，保持默认值
                renderPipeline = "内置渲染管线";
            }
            #endif
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("渲染管线:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(renderPipeline, normalStyle);
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("目标帧率:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(Application.targetFrameRate == -1 ? "无限制" : Application.targetFrameRate.ToString(), normalStyle);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        /// 绘制对象统计部分
        private void DrawObjectStatisticsSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            EditorGUILayout.BeginVertical(areaStyle);
            EditorGUILayout.LabelField("(点击数字选择对象)（点击右上角'刷新数据'）", normalStyle);
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("网格:", normalStyle, GUILayout.Width(50));
            DrawSelectableCount("MeshRenderer", _performanceData.meshCount.ToString("N0"));
            
            EditorGUILayout.LabelField("材质:", normalStyle, GUILayout.Width(40));
            DrawSelectableCount("Material", _performanceData.materialCount.ToString("N0"));
            
            EditorGUILayout.LabelField("纹理:", normalStyle, GUILayout.Width(40));
            DrawSelectableCount("Texture", _performanceData.textureCount.ToString("N0"));
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("灯光:", normalStyle, GUILayout.Width(50));
            DrawSelectableCount("Light", _performanceData.lightCount.ToString("N0"));
            
            EditorGUILayout.LabelField("相机:", normalStyle, GUILayout.Width(40));
            DrawSelectableCount("Camera", _performanceData.cameraCount.ToString("N0"));
            
            EditorGUILayout.LabelField("粒子:", normalStyle, GUILayout.Width(40));
            DrawSelectableCount("ParticleSystem", _performanceData.particleSystemCount.ToString("N0"));
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("碰撞体:", normalStyle, GUILayout.Width(50));
            DrawSelectableCount("Collider", _performanceData.colliderCount.ToString("N0"));
            
            EditorGUILayout.LabelField("刚体:", normalStyle, GUILayout.Width(40));
            DrawSelectableCount("Rigidbody", _performanceData.rigidbodyCount.ToString("N0"));
            
            EditorGUILayout.LabelField("音频:", normalStyle, GUILayout.Width(40));
            DrawSelectableCount("AudioSource", _performanceData.audioSourceCount.ToString("N0"));
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("静态:", normalStyle, GUILayout.Width(50));
            DrawSelectableCount("Static", _performanceData.staticObjectCount.ToString("N0"));
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            // 如果有错误对象，将标签显示为红色
            if (_performanceData.errorObjectCount > 0)
            {
                var originalColor = GUI.contentColor;
                GUI.contentColor = Color.red;
                EditorGUILayout.LabelField("错误:", normalStyle, GUILayout.Width(50));
                GUI.contentColor = originalColor;
            }
            else
            {
                EditorGUILayout.LabelField("错误:", normalStyle, GUILayout.Width(50));
            }
            DrawSelectableCount("Error", _performanceData.errorObjectCount.ToString("N0"));
            EditorGUILayout.EndHorizontal();
            
            // 添加快速选择按钮
            // EditorGUILayout.Space();
            // DrawQuickSelectionButtons(contentWidth);

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        /// 检查指定类型的对象是否存在
        private bool HasObjectsOfType(string objectType)
        {
            bool hasObjects = (_objectsByType.ContainsKey(objectType) && _objectsByType[objectType].Count > 0) ||
                             (_componentObjects.ContainsKey(objectType) && _componentObjects[objectType].Count > 0);
            return hasObjects;
        }

        /// 选择指定类型的所有对象
        private void SelectAllObjectsOfType(string objectType)
        {
            List<GameObject> allObjects = new List<GameObject>();
            
            if (_objectsByType.ContainsKey(objectType))
                allObjects.AddRange(_objectsByType[objectType]);
            if (_componentObjects.ContainsKey(objectType))
                allObjects.AddRange(_componentObjects[objectType]);
            
            allObjects = allObjects.Distinct().ToList();
            
            if (allObjects.Count > 0)
            {
                Selection.objects = allObjects.ToArray();
                EditorGUIUtility.PingObject(allObjects[0]);
                Debug.Log($"已选择 {allObjects.Count} 个 {objectType} 对象");
            }
            else
            {
                Debug.Log($"场景中没有找到 {objectType} 对象");
            }
        }

        /// 绘制内存使用情况部分
        private void DrawMemoryUsageSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            EditorGUILayout.BeginVertical(areaStyle);
            // EditorGUILayout.LabelField("内存使用情况", subheadingStyle);
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("三角形:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(_performanceData.totalTriangles.ToString("N0"), normalStyle);
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("顶点:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(_performanceData.totalVertices.ToString("N0"), normalStyle);
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("纹理内存:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(FormatMemorySize(_performanceData.textureMemory), normalStyle);
            EditorGUILayout.EndHorizontal();
            
            // 系统内存信息
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("系统内存:", normalStyle, GUILayout.Width(80));
            EditorGUILayout.LabelField(FormatMemorySize(System.GC.GetTotalMemory(false)), normalStyle);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        /// 绘制性能警告部分
        private void DrawPerformanceWarningsSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            if (_performanceWarnings.Count == 0)
                return;

            EditorGUILayout.BeginVertical(areaStyle);
            
            EditorGUILayout.LabelField("性能警告", subheadingStyle);
            GUI.contentColor = Color.white;
            foreach (var warning in _performanceWarnings)
            {
                Color warningColor = GetWarningColor(warning.level);
                GUI.contentColor = warningColor;

                EditorGUILayout.BeginVertical();
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(warning.level.ToString() + ":", normalStyle, GUILayout.Width(60));
                GUILayout.FlexibleSpace();
                // 添加快速修复按钮
                if (warning.level == PerformanceWarningLevel.Warning || warning.level == PerformanceWarningLevel.Critical)
                {
                    if (GUILayout.Button("选择相关对象", GUILayout.Width(100)))
                    {
                        SelectObjectsForWarning(warning);
                    }
                }
                EditorGUILayout.EndHorizontal();
                GUIStyle customLabelStyle = new GUIStyle(EditorStyles.label);
                customLabelStyle.fontSize = 14;
                customLabelStyle.wordWrap = true;
                EditorGUILayout.LabelField(warning.message, customLabelStyle);
                EditorGUILayout.EndVertical();
                
                GUI.contentColor = Color.white;
            }

            EditorGUILayout.EndVertical();
            // EditorGUILayout.Space();
        }

        /// 根据性能警告选择相关对象
        private void SelectObjectsForWarning(PerformanceWarning warning)
        {
            List<GameObject> objectsToSelect = new List<GameObject>();
            
            if (warning.title.Contains("灯光"))
            {
                objectsToSelect.AddRange(GetAllObjectsOfType("Light"));
            }
            else if (warning.title.Contains("粒子系统"))
            {
                objectsToSelect.AddRange(GetAllObjectsOfType("ParticleSystem"));
            }
            else if (warning.title.Contains("三角形"))
            {
                // 选择三角形数量最多的网格对象
                var meshObjects = GetAllObjectsOfType("MeshRenderer");
                var skinnedMeshObjects = GetAllObjectsOfType("SkinnedMeshRenderer");
                var allMeshObjects = meshObjects.Concat(skinnedMeshObjects).ToList();
                
                // 按三角形数量排序并选择前10个
                var sortedObjects = allMeshObjects
                    .Where(obj => {
                        var meshFilter = obj.GetComponent<MeshFilter>();
                        if (meshFilter != null && meshFilter.sharedMesh != null)
                            return meshFilter.sharedMesh.triangles.Length / 3 > 1000;
                        return false;
                    })
                    .OrderByDescending(obj => {
                        var meshFilter = obj.GetComponent<MeshFilter>();
                        if (meshFilter != null && meshFilter.sharedMesh != null)
                            return meshFilter.sharedMesh.triangles.Length / 3;
                        return 0;
                    })
                    .Take(10)
                    .ToList();
                
                objectsToSelect.AddRange(sortedObjects);
            }
            else if (warning.title.Contains("纹理内存"))
            {
                // 选择使用大纹理的对象
                var allObjects = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
                var objectsWithLargeTextures = allObjects
                    .Where(obj => {
                        var warningRenderer = obj.GetComponent<Renderer>();
                        if (!warningRenderer) return false;
                        foreach (var material in warningRenderer.sharedMaterials)
                        {
                            if (!material) continue;
                            var shader = material.shader;
                            if (!shader) continue;
                            for (var i = 0; i < ShaderUtil.GetPropertyCount(shader); i++)
                            {
                                if (ShaderUtil.GetPropertyType(shader, i) != ShaderUtil.ShaderPropertyType.TexEnv)
                                    continue;
                                var texture = material.GetTexture(ShaderUtil.GetPropertyName(shader, i));
                                if (texture is Texture2D tex2D && (tex2D.width > 1024 || tex2D.height > 1024))
                                {
                                    return true;
                                }
                            }
                        }
                        return false;
                    })
                    .Take(10)
                    .ToList();
                
                objectsToSelect.AddRange(objectsWithLargeTextures);
            }
            else if (warning.title.Contains("全局光照贡献对象"))
            {
                // 选择所有贡献GI的对象
                objectsToSelect.AddRange(_contributeGIObjects);
            }
            else if (warning.title.Contains("错误对象"))
            {
                // 选择所有错误对象
                objectsToSelect.AddRange(_errorObjects);
            }
            
            if (objectsToSelect.Count > 0)
            {
                Selection.objects = objectsToSelect.ToArray();
                EditorGUIUtility.PingObject(objectsToSelect[0]);
                Debug.Log($"已选择 {objectsToSelect.Count} 个与警告相关的对象");
            }
            else
            {
                Debug.Log("未找到与警告相关的对象");
            }
        }

        /// 获取指定类型的所有对象
        private List<GameObject> GetAllObjectsOfType(string objectType)
        {
            var allObjects = new List<GameObject>();
            
            if (_objectsByType.TryGetValue(objectType, out var value))
                allObjects.AddRange(value);
            if (_componentObjects.TryGetValue(objectType, out var o))
                allObjects.AddRange(o);
            
            return allObjects.Distinct().ToList();
        }

        /// 绘制详细统计部分
        private void DrawDetailedStatisticsSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            // 设置详细统计区域的宽度为200像素，可以根据需要调整这个值
            EditorGUILayout.BeginVertical(areaStyle, GUILayout.Width(contentWidth - 460));
            EditorGUILayout.LabelField("详细对象类型统计", subheadingStyle);
            EditorGUILayout.BeginVertical(EditorStyles.textArea);
            // 按对象类型排序显示
            var sortedTypes = _objectCountByType.OrderByDescending(pair => pair.Value);

            foreach (var typePair in sortedTypes)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(typePair.Key + ":", normalStyle);
                DrawSelectableCount(typePair.Key, typePair.Value.ToString("N0"));
                EditorGUILayout.EndHorizontal();
            }
            GUILayout.Space(7);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndVertical();
        }

        /// 绘制可选择的计数按钮
        private void DrawSelectableCount(string objectType, string countText)
        {
            var style = EditorStyle.Get;
            
            // 设置按钮样式为链接样式
            var buttonStyle = new GUIStyle(style.normalButton);
            buttonStyle.normal.textColor = Color.cyan;
            buttonStyle.hover.textColor = Color.white;
            buttonStyle.alignment = TextAnchor.MiddleLeft;
            buttonStyle.padding = new RectOffset(4, 4, 2, 2);
            var buttonStyle2 = new GUIStyle(style.normalButton);
            buttonStyle2.normal.textColor = Color.gray;
            buttonStyle2.hover.textColor = Color.gray;
            buttonStyle2.alignment = TextAnchor.MiddleLeft;
            
            // 检查是否有可用的对象或资源
            bool hasObjects = false;
            
            if (objectType == "Material")
            {
                hasObjects = _allMaterials.Count > 0;
            }
            else if (objectType == "Texture")
            {
                hasObjects = _allTextures.Count > 0;
            }
            else if (objectType == "Static")
            {
                hasObjects = _staticObjects.Count > 0;
            }
            else if (objectType == "Error")
            {
                hasObjects = _errorObjects.Count > 0;
            }
            else
            {
                hasObjects = (_objectsByType.ContainsKey(objectType) && _objectsByType[objectType].Count > 0) ||
                             (_componentObjects.ContainsKey(objectType) && _componentObjects[objectType].Count > 0);
            }
            
            // 如果没有对象，显示普通文本
            if (!hasObjects)
            {
                // EditorGUILayout.LabelField(countText, style.normalfont);
                // if(countText != "0")
                if (GUILayout.Button("empty", buttonStyle2, GUILayout.Width(60), GUILayout.Height(18)))
                return;
            } else if (GUILayout.Button(countText, buttonStyle, GUILayout.Width(60), GUILayout.Height(18)))
            {
                // 根据对象类型显示不同的选择菜单
                if (objectType == "Material")
                {
                    ShowMaterialSelectionMenu();
                }
                else if (objectType == "Texture")
                {
                    ShowTextureSelectionMenu();
                }
                else if (objectType == "Static")
                {
                    ShowStaticObjectSelectionMenu();
                }
                else if (objectType == "Error")
                {
                    ShowErrorObjectSelectionMenu();
                }
                else
                {
                    ShowObjectSelectionMenu(objectType);
                }
            }
        }

        /// 显示对象选择菜单
        private void ShowObjectSelectionMenu(string objectType)
        {
            GenericMenu menu = new GenericMenu();
            
            // 获取所有相关对象
            List<GameObject> allObjects = new List<GameObject>();
            
            if (_objectsByType.ContainsKey(objectType))
                allObjects.AddRange(_objectsByType[objectType]);
            if (_componentObjects.ContainsKey(objectType))
                allObjects.AddRange(_componentObjects[objectType]);
            
            // 去重
            allObjects = allObjects.Distinct().ToList();
            
            // 添加选择所有对象的选项
            menu.AddItem(new GUIContent($"选择所有 {objectType} ({allObjects.Count}个)"), false, () => {
                Selection.objects = allObjects.ToArray();
                if (allObjects.Count > 0)
                    EditorGUIUtility.PingObject(allObjects[0]);
            });
            
            menu.AddSeparator("");
            
            // 添加选择单个对象的选项
            foreach (var obj in allObjects.Take(20)) // 限制显示数量避免菜单过长
            {
                string objectName = obj.name;
                if (objectName.Length > 30)
                    objectName = objectName.Substring(0, 27) + "...";
                
                menu.AddItem(new GUIContent($"{objectName}"), false, (userData) => {
                    GameObject selectedObj = (GameObject)userData;
                    Selection.activeGameObject = selectedObj;
                    EditorGUIUtility.PingObject(selectedObj);
                }, obj);
            }
            
            // 如果对象数量超过20个，添加查看更多选项
            if (allObjects.Count > 20)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent($"... 还有 {allObjects.Count - 20} 个对象"), false, () => {
                    // 在控制台输出所有对象名称
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine($"所有 {objectType} 对象 ({allObjects.Count}个):");
                    foreach (var obj in allObjects)
                    {
                        sb.AppendLine($"  - {obj.name} (位置: {obj.transform.position})");
                    }
                    Debug.Log(sb.ToString());
                });
            }
            
            menu.ShowAsContext();
        }

        /// 显示材质选择菜单
        private void ShowMaterialSelectionMenu()
        {
            GenericMenu menu = new GenericMenu();
            
            // 添加选择所有材质的选项
            menu.AddItem(new GUIContent($"选择所有材质 ({_allMaterials.Count}个)"), false, () => {
                Selection.objects = _allMaterials.ToArray();
                if (_allMaterials.Count > 0)
                    EditorGUIUtility.PingObject(_allMaterials[0]);
            });
            
            menu.AddSeparator("");
            
            // 添加选择单个材质的选项
            foreach (var material in _allMaterials.Take(20)) // 限制显示数量避免菜单过长
            {
                string materialName = material.name;
                if (materialName.Length > 30)
                    materialName = materialName.Substring(0, 27) + "...";
                
                menu.AddItem(new GUIContent($"{materialName}"), false, (userData) => {
                    Material selectedMaterial = (Material)userData;
                    Selection.activeObject = selectedMaterial;
                    EditorGUIUtility.PingObject(selectedMaterial);
                }, material);
            }
            
            // 如果材质数量超过20个，添加查看更多选项
            if (_allMaterials.Count > 20)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent($"... 还有 {_allMaterials.Count - 20} 个材质"), false, () => {
                    // 在控制台输出所有材质名称
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine($"所有材质 ({_allMaterials.Count}个):");
                    foreach (var material in _allMaterials)
                    {
                        sb.AppendLine($"  - {material.name} (着色器: {material.shader?.name ?? "无"})");
                    }
                    Debug.Log(sb.ToString());
                });
            }
            
            menu.ShowAsContext();
        }

        /// 显示纹理选择菜单
        private void ShowTextureSelectionMenu()
        {
            GenericMenu menu = new GenericMenu();
            
            // 添加选择所有纹理的选项
            menu.AddItem(new GUIContent($"选择所有纹理 ({_allTextures.Count}个)"), false, () => {
                Selection.objects = _allTextures.ToArray();
                if (_allTextures.Count > 0)
                    EditorGUIUtility.PingObject(_allTextures[0]);
            });
            
            menu.AddSeparator("");
            
            // 添加选择单个纹理的选项
            foreach (var texture in _allTextures.Take(20)) // 限制显示数量避免菜单过长
            {
                string textureName = texture.name;
                if (textureName.Length > 30)
                    textureName = textureName.Substring(0, 27) + "...";
                
                menu.AddItem(new GUIContent($"{textureName}"), false, (userData) => {
                    Texture selectedTexture = (Texture)userData;
                    Selection.activeObject = selectedTexture;
                    EditorGUIUtility.PingObject(selectedTexture);
                }, texture);
            }
            
            // 如果纹理数量超过20个，添加查看更多选项
            if (_allTextures.Count > 20)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent($"... 还有 {_allTextures.Count - 20} 个纹理"), false, () => {
                    // 在控制台输出所有纹理名称
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine($"所有纹理 ({_allTextures.Count}个):");
                    foreach (var texture in _allTextures)
                    {
                        string textureType = texture.GetType().Name;
                        string sizeInfo = "";
                        if (texture is Texture2D tex2D)
                        {
                            sizeInfo = $" ({tex2D.width}x{tex2D.height})";
                        }
                        sb.AppendLine($"  - {texture.name}{sizeInfo} (类型: {textureType})");
                    }
                    Debug.Log(sb.ToString());
                });
            }
            
            menu.ShowAsContext();
        }

        /// 显示静态对象选择菜单
        private void ShowStaticObjectSelectionMenu()
        {
            GenericMenu menu = new GenericMenu();
            
            // 添加选择所有静态对象的选项
            menu.AddItem(new GUIContent($"选择所有静态对象 ({_staticObjects.Count}个)"), false, () => {
                Selection.objects = _staticObjects.ToArray();
                if (_staticObjects.Count > 0)
                    EditorGUIUtility.PingObject(_staticObjects[0]);
            });
            
            menu.AddSeparator("");
            
            // 添加选择单个静态对象的选项
            foreach (var obj in _staticObjects.Take(20)) // 限制显示数量避免菜单过长
            {
                string objectName = obj.name;
                if (objectName.Length > 30)
                    objectName = objectName.Substring(0, 27) + "...";
                
                // 显示静态标志信息
                var staticFlags = GameObjectUtility.GetStaticEditorFlags(obj);
                // 检查是否为全静态（所有位都设置）
                int flagsValue = (int)staticFlags;
                bool isFullyStatic = (flagsValue == -1) || (flagsValue == 2147483647);
                string flagsInfo = isFullyStatic ? " [Static]" : $" [{staticFlags}]";
                
                menu.AddItem(new GUIContent($"{objectName}{flagsInfo}"), false, (userData) => {
                    GameObject selectedObj = (GameObject)userData;
                    Selection.activeGameObject = selectedObj;
                    EditorGUIUtility.PingObject(selectedObj);
                }, obj);
            }
            
            // 如果对象数量超过20个，添加查看更多选项
            if (_staticObjects.Count > 20)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent($"... 还有 {_staticObjects.Count - 20} 个静态对象"), false, () => {
                    // 在控制台输出所有静态对象名称
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine($"所有静态对象 ({_staticObjects.Count}个):");
                    foreach (var obj in _staticObjects)
                    {
                        var staticFlags = GameObjectUtility.GetStaticEditorFlags(obj);
                        // 检查是否为全静态（所有位都设置）
                        int flagsValue = (int)staticFlags;
                        bool isFullyStatic = (flagsValue == -1) || (flagsValue == 2147483647);
                        string flagsDisplay = isFullyStatic ? "Static" : staticFlags.ToString();
                        sb.AppendLine($"  - {obj.name} (位置: {obj.transform.position}, 标志: {flagsDisplay})");
                    }
                    Debug.Log(sb.ToString());
                });
            }
            
            menu.ShowAsContext();
        }
        
        /// 显示错误对象选择菜单
        private void ShowErrorObjectSelectionMenu()
        {
            GenericMenu menu = new GenericMenu();
            
            // 添加选择所有错误对象的选项
            menu.AddItem(new GUIContent($"选择所有错误对象 ({_errorObjects.Count}个)"), false, () => {
                Selection.objects = _errorObjects.ToArray();
                if (_errorObjects.Count > 0)
                {
                    EditorGUIUtility.PingObject(_errorObjects[0]);
                    Debug.LogWarning($"已选择 {_errorObjects.Count} 个错误对象，请在 Inspector 中查看详情");
                }
            });
            
            menu.AddSeparator("");
            
            // 按错误类型分组显示
            foreach (var errorTypePair in _errorObjectsByType)
            {
                string errorType = errorTypePair.Key;
                List<GameObject> errorObjects = errorTypePair.Value;
                
                // 错误类型的友好名称
                string errorTypeName = errorType switch
                {
                    "MissingComponent" => "Missing 组件",
                    "SerializedObjectNotCreatableException" => "对象序列化错误 (SphereCollider等)",
                    "MissingMaterial" => "Missing 材质",
                    "MissingScript" => "Missing 脚本",
                    _ => errorType
                };
                
                // 添加错误类型分组标题
                menu.AddItem(new GUIContent($"{errorTypeName} ({errorObjects.Count}个)"), false, () => {
                    Selection.objects = errorObjects.ToArray();
                    if (errorObjects.Count > 0)
                    {
                        EditorGUIUtility.PingObject(errorObjects[0]);
                        Debug.LogWarning($"已选择 {errorObjects.Count} 个 {errorTypeName} 对象");
                    }
                });
                
                // 添加该类型下的单个对象
                foreach (var obj in errorObjects.Take(10)) // 每个类型最多显示10个
                {
                    string objectName = obj.name;
                    if (objectName.Length > 30)
                        objectName = objectName.Substring(0, 27) + "...";
                    
                    // 检查对象的组件信息
                    var components = obj.GetComponents<Component>();
                    int missingCount = components.Count(c => c == null);
                    string componentInfo = "";
                    
                    if (errorType == "MissingMaterial")
                    {
                        // 显示缺失材质数量
                        var renderer = obj.GetComponent<Renderer>();
                        if (renderer != null)
                        {
                            var materials = renderer.sharedMaterials;
                            int missingMatCount = materials.Count(m => m == null);
                            componentInfo = $" [缺失材质: {missingMatCount}]";
                        }
                    }
                    else if (errorType == "MissingScript")
                    {
                        // 显示缺失脚本数量
                        componentInfo = $" [缺失脚本: {missingCount}]";
                    }
                    else if (missingCount > 0)
                    {
                        componentInfo = $" [Missing: {missingCount}]";
                    }
                    else if (errorType == "SerializedObjectNotCreatableException")
                    {
                        // 尝试找出有问题的组件类型
                        var componentTypes = new System.Collections.Generic.HashSet<string>();
                        foreach (var comp in components)
                        {
                            if (comp != null)
                            {
                                var compType = comp.GetType().Name;
                                if (compType.Contains("Collider"))
                                {
                                    componentTypes.Add(compType);
                                }
                            }
                        }
                        if (componentTypes.Count > 0)
                        {
                            componentInfo = $" [{string.Join(", ", componentTypes)}]";
                        }
                    }
                    
                    menu.AddItem(new GUIContent($"  {objectName}{componentInfo}"), false, (userData) => {
                        GameObject selectedObj = (GameObject)userData;
                        Selection.activeGameObject = selectedObj;
                        EditorGUIUtility.PingObject(selectedObj);
                        
                        // 在控制台输出详细信息
                        StringBuilder detailInfo = new StringBuilder();
                        detailInfo.AppendLine($"对象: {selectedObj.name}");
                        detailInfo.AppendLine($"位置: {selectedObj.transform.position}");
                        detailInfo.AppendLine($"错误类型: {errorTypeName}");
                        
                        // 根据错误类型显示不同的详细信息
                        if (errorType == "MissingMaterial")
                        {
                            var objRenderer = selectedObj.GetComponent<Renderer>();
                            if (objRenderer != null)
                            {
                                var materials = objRenderer.sharedMaterials;
                                detailInfo.AppendLine("材质列表:");
                                for (int i = 0; i < materials.Length; i++)
                                {
                                    if (materials[i] == null)
                                    {
                                        detailInfo.AppendLine($"  [{i}] Missing Material");
                                    }
                                    else
                                    {
                                        detailInfo.AppendLine($"  [{i}] {materials[i].name}");
                                    }
                                }
                            }
                        }
                        else if (errorType == "MissingScript")
                        {
                            var objComponents = selectedObj.GetComponents<Component>();
                            detailInfo.AppendLine("组件列表:");
                            for (int i = 0; i < objComponents.Length; i++)
                            {
                                if (objComponents[i] == null)
                                {
                                    detailInfo.AppendLine($"  [{i}] Missing Script");
                                }
                                else
                                {
                                    detailInfo.AppendLine($"  [{i}] {objComponents[i].GetType().Name}");
                                }
                            }
                        }
                        else
                        {
                            var objComponents = selectedObj.GetComponents<Component>();
                            int objMissingCount = objComponents.Count(c => c == null);
                            
                            if (objMissingCount > 0)
                            {
                                detailInfo.AppendLine($"Missing 组件数量: {objMissingCount}");
                            }
                            
                            detailInfo.AppendLine("组件列表:");
                            for (int i = 0; i < objComponents.Length; i++)
                            {
                                if (objComponents[i] == null)
                                {
                                    detailInfo.AppendLine($"  [{i}] Missing (可能是 SphereCollider 等)");
                                }
                                else
                                {
                                    detailInfo.AppendLine($"  [{i}] {objComponents[i].GetType().Name}");
                                }
                            }
                        }
                        
                        Debug.LogWarning(detailInfo.ToString(), selectedObj);
                    }, obj);
                }
                
                if (errorObjects.Count > 10)
                {
                    menu.AddItem(new GUIContent($"  ... 还有 {errorObjects.Count - 10} 个"), false, null);
                }
                
                menu.AddSeparator("");
            }
            
            // 添加查看详细信息选项
            menu.AddItem(new GUIContent("在控制台查看所有错误对象详情"), false, () => {
                // 在控制台输出所有错误对象名称
                StringBuilder sb = new StringBuilder();
                sb.AppendLine($"=== 场景错误对象报告 ({_errorObjects.Count}个) ===");
                
                foreach (var errorTypePair in _errorObjectsByType)
                {
                    string errorTypeName = errorTypePair.Key switch
                    {
                        "MissingComponent" => "Missing 组件",
                        "SerializedObjectNotCreatableException" => "对象序列化错误 (SphereCollider等)",
                        "MissingMaterial" => "Missing 材质",
                        "MissingScript" => "Missing 脚本",
                        _ => errorTypePair.Key
                    };
                    
                    sb.AppendLine($"\n【{errorTypeName}】 ({errorTypePair.Value.Count}个):");
                    foreach (var obj in errorTypePair.Value)
                    {
                        var components = obj.GetComponents<Component>();
                        int missingCount = components.Count(c => c == null);
                        string missingInfo = missingCount > 0 ? $" [Missing组件数: {missingCount}]" : "";
                        
                        // 列出所有组件
                        var componentList = new System.Collections.Generic.List<string>();
                        foreach (var comp in components)
                        {
                            if (comp == null)
                            {
                                componentList.Add("Missing");
                            }
                            else
                            {
                                componentList.Add(comp.GetType().Name);
                            }
                        }
                        
                        sb.AppendLine($"  - {obj.name} (位置: {obj.transform.position}){missingInfo}");
                        sb.AppendLine($"    组件: {string.Join(", ", componentList)}");
                    }
                }
                
                sb.AppendLine("\n提示: 选择对象后在 Inspector 中可以看到具体的 Missing 组件（如 SphereCollider）");
                sb.AppendLine("SerializedObjectNotCreatableException 通常表示组件引用了已删除的资源");
                Debug.LogWarning(sb.ToString());
            });
            
            menu.ShowAsContext();
        }
        
        /// 添加组件对象到字典
        private void AddComponentObject(string componentType, GameObject gameObject)
        {
            if (!_componentObjects.ContainsKey(componentType))
                _componentObjects[componentType] = new List<GameObject>();
            _componentObjects[componentType].Add(gameObject);
        }

        /// 选择指定类型的所有对象
        private void SelectObjectsOfType(string objectType)
        {
            if (_objectsByType.ContainsKey(objectType) && _objectsByType[objectType].Count > 0)
            {
                Selection.objects = _objectsByType[objectType].ToArray();
                EditorGUIUtility.PingObject(_objectsByType[objectType][0]);
            }
        }

        /// 选择指定组件的所有对象
        private void SelectObjectsWithComponent(string componentType)
        {
            if (_componentObjects.ContainsKey(componentType) && _componentObjects[componentType].Count > 0)
            {
                Selection.objects = _componentObjects[componentType].ToArray();
                EditorGUIUtility.PingObject(_componentObjects[componentType][0]);
            }
        }

        /// 获取对象类型
        private string GetObjectType(GameObject gameObject)
        {
            // 特殊组件类型检测
            if (gameObject.GetComponent<Terrain>() != null) return "Terrain";
            if (gameObject.GetComponent<Camera>() != null) return "Camera";
            if (gameObject.GetComponent<Light>() != null) return "Light";
            if (gameObject.GetComponent<ParticleSystem>() != null) return "ParticleSystem";
            
            // 渲染器类型检测 - 按渲染器类型优先级排序
            if (gameObject.GetComponent<SkinnedMeshRenderer>() != null) return "SkinnedMeshRenderer";
            if (gameObject.GetComponent<MeshRenderer>() != null) return "MeshRenderer";
            if (gameObject.GetComponent<SpriteRenderer>() != null) return "SpriteRenderer";
            if (gameObject.GetComponent<LineRenderer>() != null) return "LineRenderer";
            
            // UI组件检测
            if (gameObject.GetComponent<Canvas>() != null) return "Canvas";
            
            // 物理组件检测
            if (gameObject.GetComponent<Collider>() != null) return "Collider";
            if (gameObject.GetComponent<Rigidbody>() != null) return "Rigidbody";
            
            // 音频组件检测
            if (gameObject.GetComponent<AudioSource>() != null) return "AudioSource";
            
            return "GameObject";
        }

        /// 估算纹理内存
        private long EstimateTextureMemory(Texture2D texture)
        {
            if (texture == null) return 0;
            
            // 使用Unity内置的纹理内存估算方法
            long memory = 0;
            
            try
            {
                // 使用Unity的Profiler获取准确的内存大小
                #if UNITY_EDITOR
                memory = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture);
                #else
                memory = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture);
                #endif
                
                // 如果无法获取准确值，则使用估算方法
                if (memory <= 0)
                {
                    memory = texture.width * texture.height;
                    
                    // 根据纹理格式估算内存占用
                    switch (texture.format)
                    {
                        case TextureFormat.RGBA32:
                        case TextureFormat.ARGB32:
                        case TextureFormat.BGRA32:
                            memory *= 4; // 32位 = 4字节
                            break;
                        case TextureFormat.RGB24:
                            memory *= 3; // 24位 = 3字节
                            break;
                        case TextureFormat.RGBAFloat:
                        case TextureFormat.RGBAHalf:
                            memory *= 8; // 浮点格式占用更多内存
                            break;
                        case TextureFormat.RGB565:
                        case TextureFormat.RGBA4444:
                            memory *= 2; // 16位 = 2字节
                            break;
                        case TextureFormat.Alpha8:
                            memory *= 1; // 8位 = 1字节
                            break;
                        case TextureFormat.DXT1:
                            memory = memory / 2; // DXT1压缩
                            break;
                        case TextureFormat.DXT5:
                            // DXT5不压缩大小，保持原值
                            break;
                        case TextureFormat.BC7:
                        case TextureFormat.BC6H:
                            // BC格式保持原大小
                            break;
                        default:
                            memory *= 4; // 默认按32位估算
                            break;
                    }
                    
                    // 考虑Mipmaps
                    if (texture.mipmapCount > 1)
                    {
                        memory = (long)(memory * 1.33f); // Mipmaps增加约33%内存
                    }
                }
            }
            catch (System.Exception)
            {
                // 如果出现异常，使用保守估算
                memory = texture.width * texture.height * 4; // 默认按RGBA32估算
            }
            
            return memory;
        }

        /// 格式化内存大小显示
        private static string FormatMemorySize(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB" };
            var order = 0;
            double size = bytes;
            
            while (size >= 1024 && order < sizes.Length - 1)
            {
                order++;
                size = size / 1024;
            }
            
            return $"{size:0.##} {sizes[order]}";
        }

        // ReSharper disable Unity.PerformanceAnalysis
        /// 绘制选中对象三角面数信息
        private void DrawSelectedObjectTriangleInfo(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            // float sectionWidth = Mathf.Min(230, contentWidth * 0.5f - 5);
            EditorGUILayout.BeginVertical(areaStyle);

            // 标题行 - 包含"选择所有层级"按钮
            // EditorGUILayout.BeginHorizontal();
            // GUI.contentColor = Color.cyan;
            // EditorGUILayout.LabelField("选中对象详细信息", subheadingStyle);
            GUI.contentColor = Color.white;
            // GUILayout.FlexibleSpace();
            // 添加"选择所有层级"按钮
            var selectedObjects = Selection.gameObjects;
            bool hasSelection = selectedObjects.Length > 0;
            GUI.enabled = hasSelection;
            GUI.backgroundColor = Color.cyan;
            if (GUILayout.Button("选择所有层级", GUILayout.Width(100)))
            {
                SceneTools.SelectAllHierarchy();
            }
            // GUILayout.Space(20);
            GUI.enabled = true;
            // EditorGUILayout.EndHorizontal();
            
            // 使用EditorStyles.textArea包裹内容
            EditorGUILayout.BeginVertical(EditorStyles.textArea);
            {
                // 获取选中对象 - 支持独立窗口的实时更新
                GameObject[] selectedObjectsInner = Selection.gameObjects;
                
                // 如果是独立窗口，检查是否有独立窗口的选中数量
                if (Parent is TestScenePerformanceAnalyzer standaloneWindow)
                {
                    // 使用独立窗口的选中数量来确保实时更新
                    int standaloneCount = standaloneWindow.StandaloneSelectedCount;
                    if (standaloneCount != selectedObjectsInner.Length)
                    {
                        // 如果数量不一致，强制更新显示
                        selectedObjectsInner = Selection.gameObjects;
                    }
                }
                
                if (selectedObjectsInner.Length == 0)
                {
                    EditorGUILayout.LabelField("未选中任何对象", normalStyle);
                }
                else
                {
                    var totalTriangles = 0;
                    var totalVertices = 0;
                    var meshCount = 0;
                    var skinnedMeshCount = 0;
                    Bounds? combinedBounds = null;
                    
                    // 统计选中对象的三角面数、顶点数和尺寸
                    foreach (var gameObject in selectedObjectsInner)
                    {
                        var meshFilter = gameObject.GetComponent<MeshFilter>();
                        if (meshFilter && meshFilter.sharedMesh)
                        {
                            totalTriangles += meshFilter.sharedMesh.triangles.Length / 3;
                            totalVertices += meshFilter.sharedMesh.vertexCount;
                            meshCount++;
                        }
                        
                        var skinnedMeshRenderer = gameObject.GetComponent<SkinnedMeshRenderer>();
                        if (skinnedMeshRenderer && skinnedMeshRenderer.sharedMesh != null)
                        {
                            totalTriangles += skinnedMeshRenderer.sharedMesh.triangles.Length / 3;
                            totalVertices += skinnedMeshRenderer.sharedMesh.vertexCount;
                            skinnedMeshCount++;
                        }
                        
                        // 计算所有选中对象的整体边界框
                        var boundsRenderer = gameObject.GetComponent<Renderer>();
                        if (!boundsRenderer) continue;
                        var worldBounds = boundsRenderer.bounds;
                            
                        if (combinedBounds == null)
                        {
                            combinedBounds = worldBounds;
                        }
                        else
                        {
                            // 正确使用Bounds.Encapsulate方法
                            Bounds tempBounds = combinedBounds.Value;
                            tempBounds.Encapsulate(worldBounds);
                            combinedBounds = tempBounds;
                        }
                    }
                    
                    // 显示基本信息 - 实时更新选中对象数量
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField("选中对象数:", normalStyle, GUILayout.Width(88));
                    EditorGUILayout.LabelField(selectedObjectsInner.Length.ToString("N0"), normalStyle);
                    EditorGUILayout.EndHorizontal();
                    
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField("网格对象:", normalStyle, GUILayout.Width(88));
                    EditorGUILayout.LabelField(meshCount.ToString("N0"), normalStyle);
                    EditorGUILayout.EndHorizontal();
                    
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField("蒙皮网格:", normalStyle, GUILayout.Width(88));
                    EditorGUILayout.LabelField(skinnedMeshCount.ToString("N0"), normalStyle);
                    EditorGUILayout.EndHorizontal();
                    
                    EditorGUILayout.Space();
                    
                    // 显示三角面数信息
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField("总三角面数:", normalStyle, GUILayout.Width(88));
                    
                    // 根据三角面数设置字体颜色
                    GUIStyle triangleCountStyle = new GUIStyle(normalStyle);
                    if (totalTriangles > 15000)
                    {
                        triangleCountStyle.normal.textColor = Color.red; // 超过15000显示红色
                    }
                    else if (totalTriangles > 8000)
                    {
                        triangleCountStyle.normal.textColor = Color.yellow; // 超过8000显示黄色
                    }
                    else if (totalTriangles == 0 && (meshCount + skinnedMeshCount) > 0)
                    {
                        triangleCountStyle.normal.textColor = Color.cyan; // 有网格但三角面数为0显示青色
                    }
                    
                    EditorGUILayout.LabelField(totalTriangles.ToString("N0"), triangleCountStyle);
                    EditorGUILayout.EndHorizontal();
                    
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField("总顶点数:", normalStyle, GUILayout.Width(88));
                    EditorGUILayout.LabelField(totalVertices.ToString("N0"), normalStyle);
                    EditorGUILayout.EndHorizontal();
                    
                    // 计算平均值
                    if (meshCount + skinnedMeshCount > 0)
                    {
                        int avgTriangles = totalTriangles / (meshCount + skinnedMeshCount);
                        int avgVertices = totalVertices / (meshCount + skinnedMeshCount);
                        
                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField("平均三角面:", normalStyle, GUILayout.Width(88));
                        
                        // 根据平均三角面数设置字体颜色
                        GUIStyle avgTriangleCountStyle = new GUIStyle(normalStyle);
                        if (avgTriangles > 5000)
                        {
                            avgTriangleCountStyle.normal.textColor = Color.red; // 超过5000显示红色
                        }
                        else if (avgTriangles > 2000)
                        {
                            avgTriangleCountStyle.normal.textColor = Color.yellow; // 超过2000显示黄色
                        }
                        
                        EditorGUILayout.LabelField(avgTriangles.ToString("N0"), avgTriangleCountStyle);
                        EditorGUILayout.EndHorizontal();
                        
                        // EditorGUILayout.BeginHorizontal();
                        // EditorGUILayout.LabelField("平均顶点:", normalStyle, GUILayout.Width(88));
                        // EditorGUILayout.LabelField(avgVertices.ToString("N0"), normalStyle);
                        // EditorGUILayout.EndHorizontal();
                    }
                    
                    // 显示尺寸信息
                    if (combinedBounds != null)
                    {
                        Vector3 combinedSize = combinedBounds.Value.size;
                        
                        EditorGUILayout.Space();
                        EditorGUILayout.LabelField("整体边界框尺寸 (米)", normalStyle);
                        
                        // 使用紧凑的固定宽度布局，避免整行过宽
                        EditorGUILayout.BeginHorizontal(GUILayout.Width(235));
                        {
                            // 长(X) - 紧凑布局
                            EditorGUILayout.LabelField("宽(X):", normalStyle, GUILayout.Width(39));
                            EditorGUILayout.LabelField($"{combinedSize.x:F1}", normalStyle, GUILayout.Width(75));
                            // 高(Z) - 紧凑布局
                            EditorGUILayout.LabelField("长(Z):", normalStyle, GUILayout.Width(39));
                            EditorGUILayout.LabelField($"{combinedSize.z:F1}", normalStyle, GUILayout.Width(75));
                            // 宽(Y) - 紧凑布局
                            EditorGUILayout.LabelField("高(Y):", normalStyle, GUILayout.Width(39));
                            EditorGUILayout.LabelField($"{combinedSize.y:F1}", normalStyle, GUILayout.Width(75));
                        }
                        EditorGUILayout.EndHorizontal();
                        
                        // 显示体积估算
                        float totalVolume = combinedSize.x * combinedSize.y * combinedSize.z;
                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField("总体积估算:", normalStyle, GUILayout.Width(80));
                        EditorGUILayout.LabelField(totalVolume.ToString("F1") + " m³", normalStyle);
                        EditorGUILayout.EndHorizontal();
                        
                        // 调试信息：显示计算的对象数量
                        int objectsWithBounds = 0;
                        foreach (var gameObject in selectedObjectsInner)
                        {
                            var countRenderer = gameObject.GetComponent<Renderer>();
                            if (countRenderer != null) objectsWithBounds++;
                        }
                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField("计算对象数:", normalStyle, GUILayout.Width(80));
                        EditorGUILayout.LabelField($"{objectsWithBounds}/{selectedObjectsInner.Length}", normalStyle);
                        EditorGUILayout.EndHorizontal();
                    }
                    else
                    {
                        EditorGUILayout.Space();
                        EditorGUILayout.LabelField("尺寸信息: 无渲染器组件", normalStyle);
                    }
                    
                    // 显示性能建议
                    EditorGUILayout.Space();
                    if (totalTriangles > 8000)
                    {
                        GUI.contentColor = Color.yellow;
                        EditorGUILayout.LabelField("⚠ 选中对象三角面数量较多，建议优化", normalStyle);
                        GUI.contentColor = Color.white;
                    }
                    else if (totalTriangles > 15000)
                    {
                        GUI.contentColor = Color.red;
                        EditorGUILayout.LabelField("⚠ 选中对象三角面数量过多，严重影响性能", normalStyle);
                        GUI.contentColor = Color.white;
                    }
                    else if (totalTriangles == 0 && (meshCount + skinnedMeshCount) > 0)
                    {
                        GUI.contentColor = Color.cyan;
                        EditorGUILayout.LabelField("ℹ 选中对象包含网格但无法获取三角面数", normalStyle);
                        GUI.contentColor = Color.white;
                    }
                }
            }
            EditorGUILayout.EndVertical();
            
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndVertical();
        }

        // ReSharper disable Unity.PerformanceAnalysis
        /// 绘制全局光照检查部分
        private void DrawGlobalIlluminationSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            // EditorGUILayout.BeginVertical();
            // EditorGUILayout.LabelField("全局光照检查", subheadingStyle);
            EditorGUILayout.BeginVertical(EditorStyles.textField);
            // 全局光照统计
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(new GUIContent("贡献GI:","收集勾选了(ContributeGlobalIllumination)的静态网格"), normalStyle, GUILayout.Width(60));
            DrawSelectableCount("ContributeGI", _contributeGIObjects.Count.ToString("N0"));
            
            EditorGUILayout.LabelField("接收GI:", normalStyle, GUILayout.Width(60));
            DrawSelectableCount("ReceiveGI", _receiveGIObjects.Count.ToString("N0"));
            
            EditorGUILayout.LabelField(new GUIContent("静态批处理:","收集取消了(DynamicOcclusion)的静态网格，会不参与合批影响DrawCall"), normalStyle, GUILayout.Width(80));
            DrawSelectableCount("StaticBatching", _staticBatchingObjects.Count.ToString("N0"));
            EditorGUILayout.EndHorizontal();
            
            // 全局光照详细统计
            if (_giObjectsByType.Count > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("按类型统计:", normalStyle);
                
                // 使用文本区域包裹详细统计
                EditorGUILayout.BeginVertical();
                var sortedGITypes = _giObjectsByType.OrderByDescending(pair => pair.Value.Count);
                
                foreach (var typePair in sortedGITypes)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField(typePair.Key + ":", normalStyle, GUILayout.Width(120));
                    DrawSelectableCount($"ContributeGI_{typePair.Key}", typePair.Value.Count.ToString("N0"));
                    EditorGUILayout.EndHorizontal();
                }
                GUILayout.Space(5);
                EditorGUILayout.EndVertical();
            }
            
            // 全局光照操作按钮
            EditorGUILayout.Space();
            DrawGlobalIlluminationActions(contentWidth);
            
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        /// 绘制全局光照操作按钮
        private void DrawGlobalIlluminationActions(float contentWidth)
        {
            var style = EditorStyle.Get;
            
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            EditorGUILayout.LabelField("快速操作:", style.normalfont, GUILayout.Width(66));
            
            // 选择所有贡献GI对象
            bool hasContributeGI = _contributeGIObjects.Count > 0;
            GUI.enabled = hasContributeGI;
            if (GUILayout.Button("选择贡献GI", style.normalButton, GUILayout.Width(100)))
            {
                SelectAllContributeGIObjects();
            }
            GUI.enabled = true;
            
            // 选择所有接收GI对象
            bool hasReceiveGI = _receiveGIObjects.Count > 0;
            GUI.enabled = hasReceiveGI;
            if (GUILayout.Button("选择接收GI", style.normalButton, GUILayout.Width(100)))
            {
                SelectAllReceiveGIObjects();
            }
            GUI.enabled = true;
            
            // 选择所有静态批处理对象
            bool hasStaticBatching = _staticBatchingObjects.Count > 0;
            GUI.enabled = hasStaticBatching;
            if (GUILayout.Button("选择静态批处理", style.normalButton, GUILayout.Width(120)))
            {
                SelectAllStaticBatchingObjects();
            }
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
            
            // 全局光照优化建议
            if (_contributeGIObjects.Count > 50)
            {
                EditorGUILayout.Space();
                GUI.contentColor = Color.yellow;
                EditorGUILayout.LabelField("⚠ 全局光照贡献对象较多，建议优化光照烘焙设置", style.normalfont);
                GUI.contentColor = Color.white;
            }
        }

        /// 选择所有贡献GI对象
        private void SelectAllContributeGIObjects()
        {
            if (_contributeGIObjects.Count > 0)
            {
                Selection.objects = _contributeGIObjects.ToArray();
                EditorGUIUtility.PingObject(_contributeGIObjects[0]);
                Debug.Log($"已选择 {_contributeGIObjects.Count} 个贡献全局光照的对象");
            }
            else
            {
                Debug.Log("场景中没有找到贡献全局光照的对象");
            }
        }

        /// 选择所有接收GI对象
        private void SelectAllReceiveGIObjects()
        {
            if (_receiveGIObjects.Count > 0)
            {
                Selection.objects = _receiveGIObjects.ToArray();
                EditorGUIUtility.PingObject(_receiveGIObjects[0]);
                Debug.Log($"已选择 {_receiveGIObjects.Count} 个接收全局光照的对象");
            }
            else
            {
                Debug.Log("场景中没有找到接收全局光照的对象");
            }
        }

        /// 选择所有静态批处理对象
        private void SelectAllStaticBatchingObjects()
        {
            if (_staticBatchingObjects.Count > 0)
            {
                Selection.objects = _staticBatchingObjects.ToArray();
                EditorGUIUtility.PingObject(_staticBatchingObjects[0]);
                Debug.Log($"已选择 {_staticBatchingObjects.Count} 个静态批处理对象");
            }
            else
            {
                Debug.Log("场景中没有找到静态批处理对象");
            }
        }

        /// 绘制资源利用率检查部分
        private void DrawResourceUtilizationSection(GUIStyle areaStyle, GUIStyle subheadingStyle, GUIStyle normalStyle, float contentWidth)
        {
            // 父容器也需要设置 ExpandHeight，才能让子元素的 ExpandHeight 生效
            EditorGUILayout.BeginVertical(areaStyle, GUILayout.ExpandHeight(true));
            EditorGUILayout.LabelField("未使用资源检查", subheadingStyle);
            
            // 显示上次扫描时间
            if (_lastResourceScanTime != System.DateTime.MinValue)
            {
                EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
                EditorGUILayout.LabelField("上次扫描时间:", normalStyle, GUILayout.Width(88));
                EditorGUILayout.LabelField(_lastResourceScanTime.ToString("HH:mm:ss"), normalStyle);
                EditorGUILayout.EndHorizontal();
            }
            
            // 扫描按钮和选项
            EditorGUILayout.BeginHorizontal(GUILayout.Width(contentWidth));
            
            GUI.enabled = !_isScanningResources;
            GUI.backgroundColor = _isScanningResources ? Color.gray : Color.green;
            if (GUILayout.Button(_isScanningResources ? "扫描中..." : "扫描未使用资源", GUILayout.Width(120)))
            {
                // 显示确认对话框
                if (EditorUtility.DisplayDialog(
                    "确认扫描",
                    "扫描未使用资源可能需要较长时间，特别是在大型项目中。\n\n是否继续？",
                    "确定",
                    "取消"))
                {
                    ScanUnusedResources();
                }
            }
            GUI.backgroundColor = Color.white;
            GUI.enabled = true;
            
            // 扫描选项
            GUILayout.Space(10);
            bool newScanAllScenes = EditorGUILayout.ToggleLeft("扫描所有场景", _scanAllScenes, GUILayout.Width(100));
            if (newScanAllScenes != _scanAllScenes)
            {
                _scanAllScenes = newScanAllScenes;
                EditorPrefs.SetBool("VicTools_ScanAllScenes", _scanAllScenes);
            }
            
            // 提示信息
            if (_scanAllScenes)
            {
                EditorGUILayout.LabelField("(包含项目中所有场景)", EditorStyles.miniLabel);
            }
            else
            {
                EditorGUILayout.LabelField("(仅 Build Settings 场景)", EditorStyles.miniLabel);
            }
            
            EditorGUILayout.EndHorizontal();
            
            // 排除列表设置
            EditorGUILayout.Space();
            _showExclusionSettings = EditorGUILayout.Foldout(_showExclusionSettings, "排除列表设置", true);
            if (_showExclusionSettings)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                
                // 排除路径列表
                EditorGUILayout.LabelField("排除的路径:", normalStyle);
                _exclusionScrollPosition = EditorGUILayout.BeginScrollView(_exclusionScrollPosition, GUILayout.Height(100));
                
                // 使用临时变量记录要删除的索引，避免在循环中直接删除导致 GUI 错误
                int pathToRemove = -1;
                for (int i = 0; i < _excludedPaths.Count; i++)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField(_excludedPaths[i], normalStyle);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("删除", GUILayout.Width(50)))
                    {
                        pathToRemove = i;
                    }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndScrollView();
                
                // 在循环外删除，确保 GUI 布局完整
                if (pathToRemove >= 0)
                {
                    _excludedPaths.RemoveAt(pathToRemove);
                    SaveExclusionSettings();
                }
                
                // 添加新排除路径 - 支持手动输入和Project窗口选择
                EditorGUILayout.BeginHorizontal();
                // 缩短标签宽度为80像素
                EditorGUILayout.LabelField("新排除路径:", normalStyle, GUILayout.Width(80));
                _newExclusionPath = EditorGUILayout.TextField(_newExclusionPath);
                if (GUILayout.Button("添加", GUILayout.Width(60)) && !string.IsNullOrEmpty(_newExclusionPath))
                {
                    if (!_excludedPaths.Contains(_newExclusionPath))
                    {
                        _excludedPaths.Add(_newExclusionPath);
                        _newExclusionPath = "";
                        SaveExclusionSettings();
                    }
                }
                // 添加"添加选中目录"按钮
                GUI.backgroundColor = Color.cyan;
                if (GUILayout.Button("Project中选中", GUILayout.Width(90)))
                {
                    AddSelectedProjectFolderToExclusion();
                }
                GUI.backgroundColor = Color.white;
                EditorGUILayout.EndHorizontal();
                
                // 排除模式列表
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("排除的模式 (通配符):", normalStyle);
                
                // 使用临时变量记录要删除的索引
                int patternToRemove = -1;
                for (int i = 0; i < _excludedPatterns.Count; i++)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField(_excludedPatterns[i], normalStyle);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("删除", GUILayout.Width(50)))
                    {
                        patternToRemove = i;
                    }
                    EditorGUILayout.EndHorizontal();
                }
                
                // 在循环外删除，确保 GUI 布局完整
                if (patternToRemove >= 0)
                {
                    _excludedPatterns.RemoveAt(patternToRemove);
                    SaveExclusionSettings();
                }
                
                // 添加新排除模式
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("新排除模式:", normalStyle, GUILayout.Width(80));
                _newExclusionPattern = EditorGUILayout.TextField(_newExclusionPattern);
                if (GUILayout.Button("添加", GUILayout.Width(60)) && !string.IsNullOrEmpty(_newExclusionPattern))
                {
                    if (!_excludedPatterns.Contains(_newExclusionPattern))
                    {
                        _excludedPatterns.Add(_newExclusionPattern);
                        _newExclusionPattern = "";
                        SaveExclusionSettings();
                    }
                }
                EditorGUILayout.EndHorizontal();
                
                // 示例说明
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("示例:", normalStyle);
                EditorGUILayout.LabelField("• 路径: Assets/GameMain/Test/", normalStyle);
                EditorGUILayout.LabelField("• 模式: *.test.* 或 Test*", normalStyle);
                
                EditorGUILayout.EndVertical();
            }
            
            // 显示扫描结果
            if (_unusedResources.Count > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField($"发现 {_unusedResources.Count} 个未使用资源", normalStyle);
                
                // 按类型统计和筛选
                if (_unusedResourcesByType.Count > 0)
                {
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.LabelField("按类型筛选 (点击复选框切换显示):", normalStyle);
                    
                // 全选/全不选按钮和单选模式
                EditorGUILayout.BeginHorizontal();
                bool allSelected = _resourceTypeFilters.Count > 0 && _resourceTypeFilters.All(kvp => kvp.Value);
                bool newAllSelected = EditorGUILayout.ToggleLeft("全选", allSelected, GUILayout.Width(80));
                if (newAllSelected != allSelected)
                {
                    // 切换所有筛选状态
                    foreach (var key in _resourceTypeFilters.Keys.ToList())
                    {
                        _resourceTypeFilters[key] = newAllSelected;
                    }
                }
                
                // 单选模式Toggle
                bool newSingleSelectMode = EditorGUILayout.ToggleLeft("单选", _isSingleSelectMode, GUILayout.Width(80));
                if (newSingleSelectMode != _isSingleSelectMode)
                {
                    _isSingleSelectMode = newSingleSelectMode;
                    
                    // 如果启用单选模式，确保最多只有一个选项被选中
                    if (_isSingleSelectMode)
                    {
                        // 检查当前是否有选中的选项
                        bool hasSelected = _resourceTypeFilters.Any(kvp => kvp.Value);
                        if (!hasSelected && _resourceTypeFilters.Count > 0)
                        {
                            // 如果没有选中的选项，选择第一个
                            var firstKey = _resourceTypeFilters.Keys.First();
                            foreach (var key in _resourceTypeFilters.Keys.ToList())
                            {
                                _resourceTypeFilters[key] = (key == firstKey);
                            }
                        }
                        else if (hasSelected)
                        {
                            // 确保只有一个选项被选中
                            bool foundFirst = false;
                            foreach (var key in _resourceTypeFilters.Keys.ToList())
                            {
                                if (_resourceTypeFilters[key] && !foundFirst)
                                {
                                    foundFirst = true;
                                }
                                else if (_resourceTypeFilters[key] && foundFirst)
                                {
                                    _resourceTypeFilters[key] = false;
                                }
                            }
                        }
                    }
                }
                
                GUILayout.FlexibleSpace();
                
                // 显示筛选后的资源数量
                int filteredCount = GetFilteredResourcesCount();
                EditorGUILayout.LabelField($"显示: {filteredCount}/{_unusedResources.Count}", normalStyle);
                EditorGUILayout.EndHorizontal();
                    
                    // 类型筛选复选框
                    EditorGUILayout.BeginHorizontal();
                    int columnCount = 0;
                    foreach (var kvp in _unusedResourcesByType.OrderByDescending(x => x.Value.Count))
                    {
                        if (columnCount >= 3) // 每行最多3个
                        {
                            EditorGUILayout.EndHorizontal();
                            EditorGUILayout.BeginHorizontal();
                            columnCount = 0;
                        }
                        
                        // 确保类型在筛选字典中
                        if (!_resourceTypeFilters.ContainsKey(kvp.Key))
                        {
                            _resourceTypeFilters[kvp.Key] = true;
                        }
                        
                        // 显示复选框
                        bool isSelected = _resourceTypeFilters[kvp.Key];
                        bool newIsSelected = EditorGUILayout.ToggleLeft($"{kvp.Key} ({kvp.Value.Count})", isSelected, GUILayout.Width(150));
                        if (newIsSelected != isSelected)
                        {
                            // 处理单选模式逻辑
                            if (_isSingleSelectMode)
                            {
                                if (newIsSelected)
                                {
                                    // 单选模式下选中一个选项：取消所有其他选项的选择
                                    foreach (var key in _resourceTypeFilters.Keys.ToList())
                                    {
                                        _resourceTypeFilters[key] = (key == kvp.Key);
                                    }
                                }
                                else
                                {
                                    // 单选模式下取消选中：如果这是唯一选中的选项，不允许取消
                                    // 检查是否还有其他选中的选项
                                    bool hasOtherSelected = _resourceTypeFilters.Any(k => k.Key != kvp.Key && k.Value);
                                    if (!hasOtherSelected)
                                    {
                                        // 如果没有其他选中的选项，保持当前选项为选中状态
                                        _resourceTypeFilters[kvp.Key] = true;
                                    }
                                }
                            }
                            else
                            {
                                // 多选模式：直接更新当前选项的状态
                                _resourceTypeFilters[kvp.Key] = newIsSelected;
                            }
                        }
                        
                        columnCount++;
                    }
                    
                    // 填充剩余空间并结束最后一行
                    if (columnCount > 0)
                    {
                        GUILayout.FlexibleSpace();
                        EditorGUILayout.EndHorizontal();
                    }
                    
                    EditorGUILayout.EndVertical();
                }
                
                // 资源列表
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("未使用资源列表:", normalStyle);
                
                // 使用 ExpandHeight 让列表自动扩展填充可用空间
                // 如果需要最小高度，可以在列表为空时添加占位空间
                _resourceScrollPosition = EditorGUILayout.BeginScrollView(
                    _resourceScrollPosition,
                    GUILayout.ExpandHeight(true)
                );
                
                // 显示筛选后的资源
                // 使用 ToList() 创建副本，避免在遍历时修改集合
                int displayedCount = 0;
                string resourceToDelete = null;
                
                foreach (var resourcePath in _unusedResources.ToList())
                {
                    // 检查资源类型是否被选中
                    string fileExtension = Path.GetExtension(resourcePath).ToLower();
                    string resourceType = GetResourceType(fileExtension);
                    
                    if (_resourceTypeFilters.ContainsKey(resourceType) && !_resourceTypeFilters[resourceType])
                    {
                        continue; // 跳过未选中的类型
                    }
                    
                    // 检查资源是否被引用
                    bool isReferenced = _resourceReferences.ContainsKey(resourcePath);
                    
                    EditorGUILayout.BeginHorizontal();
                    
                    // 如果资源被引用，使用黄色背景标记
                    if (isReferenced)
                    {
                        GUI.backgroundColor = new Color(1f, 1f, 0.7f); // 浅黄色
                    }
                    
                    // 显示资源路径
                    string displayName = Path.GetFileName(resourcePath);
                    if (isReferenced)
                    {
                        displayName += " [被引用]";
                    }
                    EditorGUILayout.LabelField(displayName, normalStyle, GUILayout.Width(200));
                    EditorGUILayout.LabelField(resourcePath, normalStyle, GUILayout.ExpandWidth(true));
                    
                    GUI.backgroundColor = Color.white;
                    
                    // GUILayout.FlexibleSpace();
                    GUI.backgroundColor = Color.cyan;
                    // 选择按钮
                    if (GUILayout.Button("选择", GUILayout.Width(50)))
                    {
                        SelectResource(resourcePath);
                    }
                    
                    // 删除按钮 - 如果被引用则显示为灰色
                    if (isReferenced)
                    {
                        GUI.backgroundColor = Color.gray;
                        GUI.enabled = false;
                    }
                    else
                    {
                        GUI.backgroundColor = Color.red;
                    }
                    
                    if (GUILayout.Button("删除", GUILayout.Width(50)))
                    {
                        resourceToDelete = resourcePath;
                    }
                    
                    GUI.enabled = true;
                    GUI.backgroundColor = Color.white;
                    
                    EditorGUILayout.EndHorizontal();
                    displayedCount++;
                }
                
                // 添加占位空间，确保滚动视图有最小高度（约6行）
                // 只有在显示的资源很少时才需要
                if (displayedCount < 6)
                {
                    GUILayout.Space((6 - displayedCount) * 20f);
                }
                
                EditorGUILayout.EndScrollView();
                
                // 在遍历结束后执行删除操作
                if (!string.IsNullOrEmpty(resourceToDelete))
                {
                    DeleteResource(resourceToDelete);
                }
                
                // 如果没有显示任何资源（所有类型都被取消选中）
                if (displayedCount == 0)
                {
                    EditorGUILayout.LabelField("没有选中任何类型，请至少选择一个资源类型", normalStyle);
                }
                
                // 批量操作按钮
                EditorGUILayout.Space();
                EditorGUILayout.BeginHorizontal();
                
                GUI.backgroundColor = Color.cyan;
                if (GUILayout.Button("选择所有未使用资源", GUILayout.Width(150)))
                {
                    SelectAllUnusedResources();
                }
                
                GUI.backgroundColor = Color.red;
                if (GUILayout.Button("删除所有未使用资源", GUILayout.Width(150)))
                {
                    DeleteAllUnusedResources();
                }
                GUI.backgroundColor = Color.white;
                
                EditorGUILayout.EndHorizontal();
            }
            else if (_isScanningResources)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("正在扫描资源...", normalStyle);
            }
            else
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("未发现未使用资源", normalStyle);
            }
            
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        /// 扫描未使用资源
        /// 扫描未使用资源 - 优化版本
        /// 使用基于依赖关系的项目级扫描，支持进度显示
        private void ScanUnusedResources()
        {
            _isScanningResources = true;
            _unusedResources.Clear();
            _unusedResourcesByType.Clear();
            _resourceTypeFilters.Clear();
            
            try
            {
                // 第一步：收集所有需要检查的资源
                EditorUtility.DisplayProgressBar("扫描未使用资源", "正在收集项目资源...", 0f);
                
                var allAssets = new List<string>();
                string[] allAssetPaths = AssetDatabase.GetAllAssetPaths();
                
                foreach (string assetPath in allAssetPaths)
                {
                    // 只处理 Assets 文件夹下的资源
                    if (!assetPath.StartsWith("Assets/"))
                        continue;
                        
                    // 跳过文件夹
                    if (AssetDatabase.IsValidFolder(assetPath))
                        continue;
                        
                    // 跳过脚本、着色器等代码文件
                    string ext = Path.GetExtension(assetPath).ToLower();
                    if (ext == ".cs" || ext == ".shader" || ext == ".cginc" || ext == ".hlsl" || 
                        ext == ".dll" || ext == ".asmdef" || ext == ".asmref")
                        continue;
                        
                    // 跳过 Editor 文件夹（编辑器专用资源）
                    if (assetPath.Contains("/Editor/"))
                        continue;
                        
                    // 跳过排除列表中的资源
                    if (IsResourceExcluded(assetPath))
                        continue;
                        
                    allAssets.Add(assetPath);
                }
                
                Debug.Log($"开始扫描 {allAssets.Count} 个资源...");
                
                // 第二步：构建项目依赖关系图
                EditorUtility.DisplayProgressBar("扫描未使用资源", "正在构建依赖关系图...", 0.1f);
                
                var usedAssets = new HashSet<string>();
                var rootAssets = new HashSet<string>();
                
                // 收集根资源（入口点）
                // 1. 构建场景（Build Settings 中的所有场景，不管是否启用）
                Debug.Log("收集构建场景...");
                foreach (var scene in EditorBuildSettings.scenes)
                {
                    if (!string.IsNullOrEmpty(scene.path))
                    {
                        rootAssets.Add(scene.path);
                        Debug.Log($"  添加构建场景: {scene.path} (启用: {scene.enabled})");
                    }
                }
                
                // 添加当前打开的所有场景（可能不在 Build Settings 中）
                for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    if (scene.IsValid() && !string.IsNullOrEmpty(scene.path))
                    {
                        if (rootAssets.Add(scene.path))
                        {
                            Debug.Log($"  添加当前打开场景: {scene.path}");
                        }
                    }
                }
                
                // 可选：扫描项目中的所有场景文件（更全面）
                if (_scanAllScenes)
                {
                    Debug.Log("扫描项目中的所有场景文件...");
                    string[] allScenePaths = AssetDatabase.FindAssets("t:Scene")
                        .Select(guid => AssetDatabase.GUIDToAssetPath(guid))
                        .Where(path => path.StartsWith("Assets/"))
                        .ToArray();
                    
                    foreach (string scenePath in allScenePaths)
                    {
                        if (rootAssets.Add(scenePath))
                        {
                            Debug.Log($"  添加项目场景: {scenePath}");
                        }
                    }
                }
                
                // 2. Graphics Settings（渲染管线、后处理等）
                // 使用 AssetDatabase 加载 GraphicsSettings
                try
                {
                    var graphicsSettingsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
                    foreach (var obj in graphicsSettingsAssets)
                    {
                        if (obj != null)
                        {
                            string path = AssetDatabase.GetAssetPath(obj);
                            if (!string.IsNullOrEmpty(path) && path.StartsWith("Assets/"))
                            {
                                rootAssets.Add(path);
                            }
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"检查 Graphics Settings 时出错: {ex.Message}");
                }
                
                // 3. Quality Settings 中的渲染管线资源
                var renderPipelineAsset = UnityEngine.QualitySettings.renderPipeline;
                if (renderPipelineAsset != null)
                {
                    string pipelinePath = AssetDatabase.GetAssetPath(renderPipelineAsset);
                    if (!string.IsNullOrEmpty(pipelinePath))
                    {
                        rootAssets.Add(pipelinePath);
                    }
                }
                
                // 检查所有 Quality Level 的渲染管线
                int qualityLevelCount = UnityEngine.QualitySettings.names.Length;
                int currentQuality = UnityEngine.QualitySettings.GetQualityLevel();
                for (int i = 0; i < qualityLevelCount; i++)
                {
                    UnityEngine.QualitySettings.SetQualityLevel(i, false);
                    var levelPipeline = UnityEngine.QualitySettings.renderPipeline;
                    if (levelPipeline != null)
                    {
                        string path = AssetDatabase.GetAssetPath(levelPipeline);
                        if (!string.IsNullOrEmpty(path))
                        {
                            rootAssets.Add(path);
                        }
                    }
                }
                UnityEngine.QualitySettings.SetQualityLevel(currentQuality, false);
                
                // 4. Resources 文件夹（运行时动态加载）
                foreach (string assetPath in allAssets)
                {
                    if (assetPath.Contains("/Resources/"))
                    {
                        rootAssets.Add(assetPath);
                    }
                }
                
                // 5. StreamingAssets 文件夹
                foreach (string assetPath in allAssets)
                {
                    if (assetPath.Contains("/StreamingAssets/"))
                    {
                        rootAssets.Add(assetPath);
                    }
                }
                
                // 6. Addressables 资源（如果启用）
                if (IsAddressablesEnabled())
                {
                    foreach (string assetPath in allAssets)
                    {
                        if (IsReferencedByAddressables(assetPath))
                        {
                            rootAssets.Add(assetPath);
                        }
                    }
                }
                
                // 7. 预加载资源（PlayerSettings 中配置的）
                var preloadedAssets = UnityEditor.PlayerSettings.GetPreloadedAssets();
                foreach (var asset in preloadedAssets)
                {
                    if (asset != null)
                    {
                        string path = AssetDatabase.GetAssetPath(asset);
                        if (!string.IsNullOrEmpty(path))
                        {
                            rootAssets.Add(path);
                        }
                    }
                }
                
                // 8. 标签管理器中的资源（Tags and Layers）
                var tagManager = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
                foreach (var obj in tagManager)
                {
                    if (obj != null)
                    {
                        string path = AssetDatabase.GetAssetPath(obj);
                        if (!string.IsNullOrEmpty(path) && path.StartsWith("Assets/"))
                        {
                            rootAssets.Add(path);
                        }
                    }
                }
                
                // 9. 输入管理器中的资源
                var inputManager = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset");
                foreach (var obj in inputManager)
                {
                    if (obj != null)
                    {
                        string path = AssetDatabase.GetAssetPath(obj);
                        if (!string.IsNullOrEmpty(path) && path.StartsWith("Assets/"))
                        {
                            rootAssets.Add(path);
                        }
                    }
                }
                
                // 10. URP/HDRP 渲染管线的 Renderer 资源和全局设置
                // 通过反射获取 URP Asset 中的 Renderer 列表
                try
                {
                    foreach (string assetPath in allAssets)
                    {
                        // 检查是否是渲染管线资源
                        if (assetPath.EndsWith(".asset"))
                        {
                            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
                            if (asset != null)
                            {
                                var assetType = asset.GetType();
                                
                                // URP/HDRP: RenderPipelineAsset
                                if (assetType.Name.Contains("UniversalRenderPipelineAsset") || 
                                    assetType.Name.Contains("HDRenderPipelineAsset"))
                                {
                                    rootAssets.Add(assetPath);
                                    Debug.Log($"  添加渲染管线资源: {assetPath}");
                                    
                                    // 获取 Renderer 列表
                                    var rendererDataListProperty = assetType.GetProperty("rendererDataList", 
                                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                                    
                                    if (rendererDataListProperty == null)
                                    {
                                        // 尝试字段
                                        var rendererDataListField = assetType.GetField("m_RendererDataList", 
                                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                                        
                                        if (rendererDataListField != null)
                                        {
                                            var rendererList = rendererDataListField.GetValue(asset);
                                            if (rendererList != null && rendererList is System.Collections.IEnumerable enumerable)
                                            {
                                                foreach (var renderer in enumerable)
                                                {
                                                    if (renderer != null && renderer is UnityEngine.Object rendererObj)
                                                    {
                                                        string rendererPath = AssetDatabase.GetAssetPath(rendererObj);
                                                        if (!string.IsNullOrEmpty(rendererPath))
                                                        {
                                                            rootAssets.Add(rendererPath);
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                    else
                                    {
                                        var rendererList = rendererDataListProperty.GetValue(asset);
                                        if (rendererList != null && rendererList is System.Collections.IEnumerable enumerable)
                                        {
                                            foreach (var renderer in enumerable)
                                            {
                                                if (renderer != null && renderer is UnityEngine.Object rendererObj)
                                                {
                                                    string rendererPath = AssetDatabase.GetAssetPath(rendererObj);
                                                    if (!string.IsNullOrEmpty(rendererPath))
                                                    {
                                                        rootAssets.Add(rendererPath);
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                                // URP/HDRP: GlobalSettings
                                else if (assetType.Name.Contains("UniversalRenderPipelineGlobalSettings") || 
                                         assetType.Name.Contains("HDRenderPipelineGlobalSettings") ||
                                         assetType.Name.Contains("RenderPipelineGlobalSettings"))
                                {
                                    rootAssets.Add(assetPath);
                                    Debug.Log($"  添加渲染管线全局设置: {assetPath}");
                                }
                            }
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"检查渲染管线 Renderer 时出错: {ex.Message}");
                }
                
                Debug.Log($"找到 {rootAssets.Count} 个根资源（入口点）");
                
                // 输出前几个根资源用于调试
                int debugCount = 0;
                foreach (var root in rootAssets)
                {
                    Debug.Log($"  根资源: {root}");
                    debugCount++;
                    if (debugCount >= 5) break;
                }
                if (rootAssets.Count > 5)
                {
                    Debug.Log($"  ... 还有 {rootAssets.Count - 5} 个根资源");
                }
                
                // 第三步：从根资源开始，递归收集所有依赖
                EditorUtility.DisplayProgressBar("扫描未使用资源", "正在分析依赖关系...", 0.3f);
                
                int processedCount = 0;
                foreach (var rootAsset in rootAssets)
                {
                    CollectDependencies(rootAsset, usedAssets);
                    
                    processedCount++;
                    if (processedCount % 10 == 0)
                    {
                        float progress = 0.3f + (0.4f * processedCount / rootAssets.Count);
                        EditorUtility.DisplayProgressBar("扫描未使用资源", 
                            $"正在分析依赖关系... ({processedCount}/{rootAssets.Count})", progress);
                    }
                }
                
                Debug.Log($"依赖关系分析完成，共 {usedAssets.Count} 个被使用的资源");
                
                // 第四步：找出未被使用的资源
                EditorUtility.DisplayProgressBar("扫描未使用资源", "正在识别未使用资源...", 0.7f);
                
                int checkedCount = 0;
                foreach (string assetPath in allAssets)
                {
                    if (!usedAssets.Contains(assetPath))
                    {
                        // 额外检查：代码中的动态引用
                        if (!IsReferencedInCode(assetPath))
                        {
                            string fileExtension = Path.GetExtension(assetPath).ToLower();
                            string resourceType = GetResourceType(fileExtension);
                            
                            // 排除某些类型
                            if (resourceType != "Other")
                            {
                                _unusedResources.Add(assetPath);
                                
                                if (!_unusedResourcesByType.ContainsKey(resourceType))
                                    _unusedResourcesByType[resourceType] = new List<string>();
                                
                                _unusedResourcesByType[resourceType].Add(assetPath);
                            }
                        }
                    }
                    
                    checkedCount++;
                    if (checkedCount % 100 == 0)
                    {
                        float progress = 0.7f + (0.2f * checkedCount / allAssets.Count);
                        EditorUtility.DisplayProgressBar("扫描未使用资源", 
                            $"正在识别未使用资源... ({checkedCount}/{allAssets.Count})", progress);
                    }
                }
                
                // 第五步：检查未使用资源之间的依赖关系
                EditorUtility.DisplayProgressBar("扫描未使用资源", "正在检查资源依赖关系...", 0.9f);
                Debug.Log("正在检查未使用资源的依赖关系...");
                
                _resourceReferences.Clear();
                
                // 构建未使用资源的 GUID 映射
                Dictionary<string, string> unusedGuidToPathMap = new Dictionary<string, string>();
                foreach (string resourcePath in _unusedResources)
                {
                    string guid = AssetDatabase.AssetPathToGUID(resourcePath);
                    if (!string.IsNullOrEmpty(guid))
                    {
                        unusedGuidToPathMap[guid] = resourcePath;
                    }
                }
                
                // 获取所有非未使用资源（这些是保留的资源）
                string[] keptAssetPaths = AssetDatabase.GetAllAssetPaths()
                    .Where(p => p.StartsWith("Assets/") && 
                               !AssetDatabase.IsValidFolder(p) && 
                               !_unusedResources.Contains(p))
                    .ToArray();
                
                // 检查每个保留的资源是否引用了未使用的资源
                for (int i = 0; i < keptAssetPaths.Length; i++)
                {
                    string assetPath = keptAssetPaths[i];
                    
                    if (i % 50 == 0)
                    {
                        float progress = 0.9f + (0.09f * i / keptAssetPaths.Length);
                        EditorUtility.DisplayProgressBar("扫描未使用资源", 
                            $"正在检查依赖关系... ({i + 1}/{keptAssetPaths.Length})", progress);
                    }
                    
                    // 方法1: 使用 AssetDatabase.GetDependencies 检查
                    string[] dependencies = AssetDatabase.GetDependencies(assetPath, true);
                    foreach (string dependency in dependencies)
                    {
                        if (_unusedResources.Contains(dependency))
                        {
                            if (!_resourceReferences.ContainsKey(dependency))
                                _resourceReferences[dependency] = new List<string>();
                            
                            if (!_resourceReferences[dependency].Contains(assetPath))
                                _resourceReferences[dependency].Add(assetPath);
                        }
                    }
                    
                    // 方法2: 对于 Prefab 和场景文件，额外检查 GUID 引用
                    string ext = Path.GetExtension(assetPath).ToLower();
                    if (ext == ".prefab" || ext == ".unity" || ext == ".asset" || ext == ".mat")
                    {
                        try
                        {
                            string fileContent = System.IO.File.ReadAllText(assetPath);
                            
                            // 检查文件中是否包含未使用资源的 GUID
                            foreach (var kvp in unusedGuidToPathMap)
                            {
                                string guid = kvp.Key;
                                string resourcePath = kvp.Value;
                                
                                // 使用正则表达式查找 GUID 引用
                                if (System.Text.RegularExpressions.Regex.IsMatch(fileContent, 
                                    $@"guid:\s*{guid}\b", 
                                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                {
                                    if (!_resourceReferences.ContainsKey(resourcePath))
                                        _resourceReferences[resourcePath] = new List<string>();
                                    
                                    if (!_resourceReferences[resourcePath].Contains(assetPath))
                                        _resourceReferences[resourcePath].Add(assetPath);
                                }
                            }
                        }
                        catch (System.Exception ex)
                        {
                            Debug.LogWarning($"检查文件 {assetPath} 时出错: {ex.Message}");
                        }
                    }
                }
                
                // 统计被引用的资源数量
                int referencedCount = _resourceReferences.Count;
                Debug.Log($"依赖关系检查完成，发现 {referencedCount} 个未使用资源被其他资源引用");
                if (referencedCount > 0)
                {
                    Debug.LogWarning($"警告: 有 {referencedCount} 个未使用资源被其他资源引用，删除时将自动跳过");
                }
                
                // 初始化类型筛选状态
                foreach (var resourceType in _unusedResourcesByType.Keys)
                {
                    _resourceTypeFilters[resourceType] = true;
                }
                
                _lastResourceScanTime = System.DateTime.Now;
                
                EditorUtility.ClearProgressBar();
                Debug.Log($"扫描完成: 发现 {_unusedResources.Count} 个未使用资源");
                
                // 显示详细统计
                foreach (var kvp in _unusedResourcesByType)
                {
                    Debug.Log($"  - {kvp.Key}: {kvp.Value.Count} 个");
                }
            }
            catch (System.Exception ex)
            {
                EditorUtility.ClearProgressBar();
                Debug.LogError($"扫描资源时出错: {ex.Message}\n{ex.StackTrace}");
            }
            finally
            {
                _isScanningResources = false;
                EditorUtility.ClearProgressBar();
            }
        }
        
        /// 递归收集资源的所有依赖
        private void CollectDependencies(string assetPath, HashSet<string> usedAssets)
        {
            // 避免重复处理
            if (usedAssets.Contains(assetPath))
                return;
                
            usedAssets.Add(assetPath);
            
            // 特殊处理 Prefab 文件，检查嵌套 Prefab 引用
            string ext = Path.GetExtension(assetPath).ToLower();
            if (ext == ".prefab")
            {
                CollectPrefabDependencies(assetPath, usedAssets);
            }
            
            // 获取所有依赖（包括间接依赖）
            // 第二个参数为 true 表示递归获取所有依赖
            string[] dependencies = AssetDatabase.GetDependencies(assetPath, true);
            
            foreach (string dependency in dependencies)
            {
                // 避免重复处理
                if (usedAssets.Contains(dependency))
                    continue;
                    
                // 只处理 Assets 文件夹下的资源
                if (!dependency.StartsWith("Assets/"))
                    continue;
                    
                // 跳过脚本文件
                string depExt = Path.GetExtension(dependency).ToLower();
                if (depExt == ".cs" || depExt == ".dll")
                    continue;
                    
                // 标记为已使用
                usedAssets.Add(dependency);
                
                // 如果依赖也是 Prefab，递归检查其嵌套依赖
                if (depExt == ".prefab")
                {
                    CollectPrefabDependencies(dependency, usedAssets);
                }
            }
        }
        
        /// 收集 Prefab 的嵌套依赖，包括通过 GUID 引用的缺失 Prefab
        private void CollectPrefabDependencies(string prefabPath, HashSet<string> usedAssets)
        {
            try
            {
                // 读取 Prefab 文件内容，查找 GUID 引用
                string prefabContent = System.IO.File.ReadAllText(prefabPath);
                
                // 使用正则表达式查找所有 GUID 引用
                // Prefab 中的引用格式通常是: guid: xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx
                var guidMatches = System.Text.RegularExpressions.Regex.Matches(
                    prefabContent, 
                    @"guid:\s*([a-f0-9]{32})",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                
                foreach (System.Text.RegularExpressions.Match match in guidMatches)
                {
                    if (match.Groups.Count > 1)
                    {
                        string guid = match.Groups[1].Value;
                        string referencedPath = AssetDatabase.GUIDToAssetPath(guid);
                        
                        // 如果找到了对应的资源路径，标记为已使用
                        if (!string.IsNullOrEmpty(referencedPath) && 
                            referencedPath.StartsWith("Assets/") &&
                            !usedAssets.Contains(referencedPath))
                        {
                            usedAssets.Add(referencedPath);
                            
                            // 如果引用的也是 Prefab，递归处理
                            string refExt = Path.GetExtension(referencedPath).ToLower();
                            if (refExt == ".prefab")
                            {
                                CollectPrefabDependencies(referencedPath, usedAssets);
                            }
                        }
                    }
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"读取 Prefab 依赖时出错 ({prefabPath}): {ex.Message}");
            }
        }

        /// 获取构建场景列表
        private List<string> GetBuildScenes()
        {
            List<string> buildScenes = new List<string>();
            
            try
            {
                // 使用Unity标准的EditorBuildSettings.scenes获取构建场景
                // 这是最可靠的方法，直接获取用户在Build Settings中配置的场景
                EditorBuildSettingsScene[] editorBuildScenes = EditorBuildSettings.scenes;
                
                if (editorBuildScenes == null || editorBuildScenes.Length == 0)
                {
                    Debug.LogWarning("构建设置中没有配置任何场景，将使用备用检查逻辑");
                    return buildScenes;
                }
                
                // 收集所有启用的构建场景
                foreach (EditorBuildSettingsScene scene in editorBuildScenes)
                {
                    if (scene.enabled && !string.IsNullOrEmpty(scene.path))
                    {
                        buildScenes.Add(scene.path);
                    }
                }
                
                Debug.Log($"从构建设置中获取到 {buildScenes.Count} 个构建场景");
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"获取构建场景列表时出错: {ex.Message}");
            }
            
            return buildScenes;
        }

        /// 检查资源是否被构建场景引用
        private bool IsReferencedByBuildScenes(string assetPath)
        {
            // 获取构建场景列表
            List<string> buildScenes = GetBuildScenes();
            
            // 如果构建场景列表为空，返回false
            if (buildScenes.Count == 0)
            {
                return false;
            }
            
            // 检查资源是否被任何构建场景引用
            foreach (string scenePath in buildScenes)
            {
                // 检查场景本身是否引用了该资源
                if (IsAssetReferencedBy(scenePath, assetPath))
                {
                    return true;
                }
                
                // 检查场景的依赖资源是否引用了该资源
                string[] sceneDependencies = AssetDatabase.GetDependencies(new string[] { scenePath }, true);
                foreach (string dependency in sceneDependencies)
                {
                    if (dependency == assetPath)
                    {
                        return true;
                    }
                    
                    // 检查依赖资源的依赖
                    if (IsAssetReferencedBy(dependency, assetPath))
                    {
                        return true;
                    }
                }
            }
            
            return false;
        }

        /// 清理过期缓存
        private void CleanupExpiredCache()
        {
            float currentTime = Time.realtimeSinceStartup;
            
            // 检查是否达到清理间隔
            if (currentTime - _lastCacheCleanupTime < CACHE_CLEANUP_INTERVAL)
            {
                return; // 未达到清理间隔，跳过清理
            }
            
            // 记录清理开始时间
            _lastCacheCleanupTime = currentTime;
            
            // 收集过期的缓存键
            List<string> expiredKeys = new List<string>();
            
            foreach (var kvp in _resourceUsageCache)
            {
                if (kvp.Value.IsExpired(currentTime))
                {
                    expiredKeys.Add(kvp.Key);
                }
            }
            
            // 移除过期缓存
            foreach (string key in expiredKeys)
            {
                _resourceUsageCache.Remove(key);
            }
            
            // 如果清理了大量缓存，记录日志
            if (expiredKeys.Count > 0)
            {
                Debug.Log($"清理了 {expiredKeys.Count} 个过期缓存条目");
            }
        }
        
        /// 检查资源是否被使用（改进版，支持Addressables和更多特殊文件夹）
        private bool IsResourceUsed(string assetPath)
        {
            // 定期清理过期缓存
            CleanupExpiredCache();
            
            // 检查缓存
            if (_resourceUsageCache.TryGetValue(assetPath, out ResourceCacheEntry cacheEntry))
            {
                // 检查缓存是否过期
                if (!cacheEntry.IsExpired(Time.realtimeSinceStartup) && !cacheEntry.IsFileModified(assetPath))
                {
                    return cacheEntry.IsUsed;
                }
            }
            
            bool isUsed = IsResourceUsedInternal(assetPath);
            
            // 缓存结果
            _resourceUsageCache[assetPath] = ResourceCacheEntry.Create(isUsed, assetPath);
            
            return isUsed;
        }
        
        /// 内部资源使用检查逻辑（增强版）
        private bool IsResourceUsedInternal(string assetPath)
        {
            // 0. 检查是否在排除列表中
            if (IsResourceExcluded(assetPath))
            {
                return true; // 如果在排除列表中，视为"已使用"
            }
            
            // 1. 检查是否在特殊文件夹中（这些文件夹的资源会被自动包含）
            if (IsInSpecialFolder(assetPath))
            {
                return true;
            }
            
            // 2. 检查是否被Addressables系统引用
            if (IsReferencedByAddressables(assetPath))
            {
                return true;
            }
            
            // 3. 检查是否被构建场景引用
            if (IsReferencedByBuildScenes(assetPath))
            {
                return true;
            }
            
            // 4. 检查是否在代码中被引用（Resources.Load等）
            if (IsReferencedInCode(assetPath))
            {
                return true;
            }
            
            // 5. 检查是否被预制件引用
            if (IsReferencedByPrefabs(assetPath))
            {
                return true;
            }
            
            // 6. 检查是否被材质引用
            if (IsReferencedByMaterials(assetPath))
            {
                return true;
            }
            
            // 7. 检查是否被动画控制器引用
            if (IsReferencedByAnimators(assetPath))
            {
                return true;
            }
            
            // 8. 检查是否被脚本化对象引用
            if (IsReferencedByScriptableObjects(assetPath))
            {
                return true;
            }
            
            // 9. 检查是否被其他资源引用（备用检查）
            return IsResourceUsedFallback(assetPath);
        }
        
        /// 检查资源是否在特殊文件夹中
        private bool IsInSpecialFolder(string assetPath)
        {
            // Resources文件夹 - 打包时会被自动包含
            if (assetPath.Contains("/Resources/"))
                return true;
                
            // StreamingAssets文件夹 - 打包时会被包含
            if (assetPath.Contains("/StreamingAssets/"))
                return true;
                
            // Plugins文件夹 - 插件资源会被包含
            if (assetPath.Contains("/Plugins/"))
                return true;
                
            // Standard Assets文件夹 - 标准资源会被包含
            if (assetPath.Contains("/Standard Assets/"))
                return true;
                
            // Gizmos文件夹 - 编辑器图标资源
            if (assetPath.Contains("/Gizmos/"))
                return true;
                
            // Editor Default Resources文件夹 - 编辑器默认资源
            if (assetPath.Contains("/Editor Default Resources/"))
                return true;
                
            // Editor文件夹 - 编辑器专用资源，打包时不会包含
            if (assetPath.Contains("/Editor/"))
                return false; // 编辑器资源不被视为"使用"
                
            // 检查文件扩展名，某些类型的文件总是会被包含
            string extension = Path.GetExtension(assetPath).ToLower();
            if (extension == ".cs" || extension == ".shader" || extension == ".cginc" || extension == ".hlsl")
                return false; // 代码和着色器文件不被视为"使用"
                
            return false;
        }
        
        /// 检查资源是否被Addressables系统引用（优化版）
        private bool IsReferencedByAddressables(string assetPath)
        {
            #if UNITY_2021_3_OR_NEWER
            try
            {
                // 检查项目是否启用了Addressables
                if (!IsAddressablesEnabled())
                {
                    return false;
                }
                
                // 获取资源的GUID
                string guid = AssetDatabase.AssetPathToGUID(assetPath);
                if (string.IsNullOrEmpty(guid))
                {
                    return false;
                }
                
                // 使用Addressables API检查资源是否被引用
                // 方法1：检查资源是否在Addressables设置中
                if (IsAssetInAddressablesSettings(guid))
                {
                    return true;
                }
                
                // 方法2：检查资源是否被任何Addressables组引用
                if (IsAssetReferencedByAddressablesGroups(guid))
                {
                    return true;
                }
                
                // 方法3：检查资源是否在Addressables标签中
                if (IsAssetInAddressablesLabels(guid))
                {
                    return true;
                }
                
                return false;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"检查Addressables引用时出错: {ex.Message}");
                return false;
            }
            #else
            // 旧版本Unity不支持Addressables
            return false;
            #endif
        }
        
        /// 检查资源是否在Addressables设置中
        private bool IsAssetInAddressablesSettings(string guid)
        {
            #if UNITY_2021_3_OR_NEWER
            try
            {
                // 使用反射访问Addressables设置
                // 这是一个更可靠的检查方法，避免直接依赖可能变化的API
                System.Type addressableAssetSettingsType = System.Type.GetType("UnityEditor.AddressableAssets.AddressableAssetSettings, Unity.Addressables.Editor");
                if (addressableAssetSettingsType == null)
                {
                    return false;
                }
                
                // 获取默认设置
                var getSettingsMethod = addressableAssetSettingsType.GetMethod("GetDefault", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (getSettingsMethod == null)
                {
                    return false;
                }
                
                var settings = getSettingsMethod.Invoke(null, null);
                if (settings == null)
                {
                    return false;
                }
                
                // 检查资源是否在设置中
                var findAssetEntryMethod = settings.GetType().GetMethod("FindAssetEntry", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (findAssetEntryMethod == null)
                {
                    return false;
                }
                
                var assetEntry = findAssetEntryMethod.Invoke(settings, new object[] { guid });
                return assetEntry != null;
            }
            catch
            {
                return false;
            }
            #else
            return false;
            #endif
        }
        
        /// 检查资源是否被Addressables组引用
        private bool IsAssetReferencedByAddressablesGroups(string guid)
        {
            #if UNITY_2021_3_OR_NEWER
            try
            {
                // 获取所有Addressables组
                System.Type addressableAssetSettingsType = System.Type.GetType("UnityEditor.AddressableAssets.AddressableAssetSettings, Unity.Addressables.Editor");
                if (addressableAssetSettingsType == null)
                {
                    return false;
                }
                
                var getSettingsMethod = addressableAssetSettingsType.GetMethod("GetDefault", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (getSettingsMethod == null)
                {
                    return false;
                }
                
                var settings = getSettingsMethod.Invoke(null, null);
                if (settings == null)
                {
                    return false;
                }
                
                // 获取组列表
                var groupsProperty = settings.GetType().GetProperty("groups", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (groupsProperty == null)
                {
                    return false;
                }
                
                var groups = groupsProperty.GetValue(settings) as System.Collections.IEnumerable;
                if (groups == null)
                {
                    return false;
                }
                
                // 遍历所有组，检查是否包含该资源
                foreach (var group in groups)
                {
                    var entriesProperty = group.GetType().GetProperty("entries", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (entriesProperty == null)
                    {
                        continue;
                    }
                    
                    var entries = entriesProperty.GetValue(group) as System.Collections.IEnumerable;
                    if (entries == null)
                    {
                        continue;
                    }
                    
                    foreach (var entry in entries)
                    {
                        var guidProperty = entry.GetType().GetProperty("guid", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                        if (guidProperty == null)
                        {
                            continue;
                        }
                        
                        var entryGuid = guidProperty.GetValue(entry) as string;
                        if (entryGuid == guid)
                        {
                            return true;
                        }
                    }
                }
                
                return false;
            }
            catch
            {
                return false;
            }
            #else
            return false;
            #endif
        }
        
        /// 检查资源是否在Addressables标签中
        private bool IsAssetInAddressablesLabels(string guid)
        {
            #if UNITY_2021_3_OR_NEWER
            try
            {
                // 检查资源是否被任何Addressables标签引用
                // 这是一个简化的检查，实际实现可能需要更复杂的逻辑
                // 对于大多数项目，如果资源在Addressables设置中，它通常会有标签
                
                // 这里可以添加更复杂的标签检查逻辑
                // 由于Addressables API可能因版本而异，这里使用简化实现
                return false;
            }
            catch
            {
                return false;
            }
            #else
            return false;
            #endif
        }
        
        /// 检查项目是否启用了Addressables
        private bool IsAddressablesEnabled()
        {
            #if UNITY_2021_3_OR_NEWER
            try
            {
                // 检查Addressables包是否已安装
                // 这是一个简化的检查，实际实现可能需要更准确的方法
                return Directory.Exists("Assets/AddressableAssetsData");
            }
            catch
            {
                return false;
            }
            #else
            return false;
            #endif
        }
        
        /// 检查资源是否被预制件引用
        private bool IsReferencedByPrefabs(string assetPath)
        {
            try
            {
                // 获取所有预制件
                string[] allPrefabs = AssetDatabase.FindAssets("t:Prefab");
                
                foreach (string guid in allPrefabs)
                {
                    string prefabPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(prefabPath))
                        continue;
                    
                    // 检查预制件是否引用了该资源
                    string[] dependencies = AssetDatabase.GetDependencies(new string[] { prefabPath }, true);
                    if (dependencies.Contains(assetPath))
                    {
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 被预制件引用: {prefabPath}");
                        return true;
                    }
                }
                
                return false;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"检查预制件引用时出错: {ex.Message}");
                return false;
            }
        }
        
        /// 检查资源是否被材质引用
        private bool IsReferencedByMaterials(string assetPath)
        {
            try
            {
                // 获取所有材质
                string[] allMaterials = AssetDatabase.FindAssets("t:Material");
                
                foreach (string guid in allMaterials)
                {
                    string materialPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(materialPath))
                        continue;
                    
                    // 检查材质是否引用了该资源
                    string[] dependencies = AssetDatabase.GetDependencies(new string[] { materialPath }, true);
                    if (dependencies.Contains(assetPath))
                    {
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 被材质引用: {materialPath}");
                        return true;
                    }
                }
                
                return false;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"检查材质引用时出错: {ex.Message}");
                return false;
            }
        }
        
        /// 检查资源是否被动画控制器引用
        private bool IsReferencedByAnimators(string assetPath)
        {
            try
            {
                // 获取所有动画控制器
                string[] allAnimators = AssetDatabase.FindAssets("t:AnimatorController");
                
                foreach (string guid in allAnimators)
                {
                    string animatorPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(animatorPath))
                        continue;
                    
                    // 检查动画控制器是否引用了该资源
                    string[] dependencies = AssetDatabase.GetDependencies(new string[] { animatorPath }, true);
                    if (dependencies.Contains(assetPath))
                    {
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 被动画控制器引用: {animatorPath}");
                        return true;
                    }
                }
                
                // 检查动画剪辑
                string[] allAnimations = AssetDatabase.FindAssets("t:AnimationClip");
                
                foreach (string guid in allAnimations)
                {
                    string animationPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(animationPath))
                        continue;
                    
                    // 检查动画剪辑是否引用了该资源
                    string[] dependencies = AssetDatabase.GetDependencies(new string[] { animationPath }, true);
                    if (dependencies.Contains(assetPath))
                    {
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 被动画剪辑引用: {animationPath}");
                        return true;
                    }
                }
                
                return false;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"检查动画控制器引用时出错: {ex.Message}");
                return false;
            }
        }
        
        /// 检查资源是否被脚本化对象引用
        private bool IsReferencedByScriptableObjects(string assetPath)
        {
            try
            {
                // 获取所有脚本化对象
                string[] allScriptableObjects = AssetDatabase.FindAssets("t:ScriptableObject");
                
                foreach (string guid in allScriptableObjects)
                {
                    string soPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(soPath))
                        continue;
                    
                    // 跳过非.asset文件（如.cs文件）
                    if (!soPath.EndsWith(".asset"))
                        continue;
                    
                    // 检查脚本化对象是否引用了该资源
                    string[] dependencies = AssetDatabase.GetDependencies(new string[] { soPath }, true);
                    if (dependencies.Contains(assetPath))
                    {
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 被脚本化对象引用: {soPath}");
                        return true;
                    }
                }
                
                return false;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"检查脚本化对象引用时出错: {ex.Message}");
                return false;
            }
        }
        
        /// 检查资源是否在代码中被引用（增强版）
        private bool IsReferencedInCode(string assetPath)
        {
            try
            {
                // 获取资源的文件名（不含扩展名）和完整路径
                string fileName = Path.GetFileNameWithoutExtension(assetPath);
                string assetName = Path.GetFileName(assetPath);
                
                // 扫描项目中的所有C#脚本
                string[] allScripts = Directory.GetFiles(Application.dataPath, "*.cs", SearchOption.AllDirectories);
                
                // 并行处理以提高性能（对于大型项目）
                bool foundReference = false;
                System.Threading.Tasks.Parallel.ForEach(allScripts, (scriptPath, state) =>
                {
                    // 跳过编辑器脚本（可选）
                    if (scriptPath.Contains("/Editor/") && !scriptPath.Contains("Assets/Editor/VicTools/"))
                        return;
                    
                    // 检查脚本是否引用了该资源
                    if (CheckScriptForResourceReference(scriptPath, assetPath, fileName, assetName))
                    {
                        foundReference = true;
                        state.Stop(); // 找到引用后停止搜索
                    }
                });
                
                return foundReference;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"检查代码引用时出错: {ex.Message}");
                return false;
            }
        }
        
        /// 检查脚本是否引用了指定资源（增强版）
        private bool CheckScriptForResourceReference(string scriptPath, string assetPath, string fileName, string assetName)
        {
            try
            {
                // 读取脚本内容
                string scriptContent = File.ReadAllText(scriptPath);
                
                // 检查常见的资源加载模式
                
                // 1. Resources.Load 调用（支持各种重载）
                if (scriptContent.Contains("Resources.Load"))
                {
                    // 检查是否包含资源文件名（带或不带扩展名）
                    if (scriptContent.Contains($"\"{fileName}\"") || 
                        scriptContent.Contains($"'{fileName}'") ||
                        scriptContent.Contains($"\"{assetName}\"") ||
                        scriptContent.Contains($"'{assetName}'"))
                    {
                        // 进一步检查路径模式
                        string relativePath = GetRelativeResourcePath(assetPath);
                        if (!string.IsNullOrEmpty(relativePath) && scriptContent.Contains(relativePath))
                        {
                            Debug.Log($"资源 {Path.GetFileName(assetPath)} 在代码中被引用: {Path.GetFileName(scriptPath)} (Resources.Load)");
                            return true;
                        }
                        
                        // 如果脚本包含文件名，也认为是引用
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 在代码中被引用: {Path.GetFileName(scriptPath)} (文件名匹配)");
                        return true;
                    }
                }
                
                // 2. AssetDatabase.LoadAssetAtPath 调用
                if (scriptContent.Contains("AssetDatabase.LoadAssetAtPath"))
                {
                    if (scriptContent.Contains($"\"{assetPath}\"") || 
                        scriptContent.Contains($"'{assetPath}'"))
                    {
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 在代码中被引用: {Path.GetFileName(scriptPath)} (AssetDatabase.LoadAssetAtPath)");
                        return true;
                    }
                }
                
                // 3. Resources.LoadAll 调用（可能引用文件夹）
                if (scriptContent.Contains("Resources.LoadAll"))
                {
                    // 检查资源是否在Resources文件夹中
                    if (assetPath.Contains("/Resources/"))
                    {
                        string resourcesPath = GetResourcesRelativePath(assetPath);
                        if (!string.IsNullOrEmpty(resourcesPath) && scriptContent.Contains(resourcesPath))
                        {
                            Debug.Log($"资源 {Path.GetFileName(assetPath)} 在代码中被引用: {Path.GetFileName(scriptPath)} (Resources.LoadAll)");
                            return true;
                        }
                    }
                }
                
                // 4. Addressables.LoadAssetAsync 调用
                if (scriptContent.Contains("Addressables.LoadAssetAsync"))
                {
                    // 检查是否包含资源地址
                    string address = GetAddressableAddress(assetPath);
                    if (!string.IsNullOrEmpty(address) && scriptContent.Contains($"\"{address}\""))
                    {
                        Debug.Log($"资源 {Path.GetFileName(assetPath)} 在代码中被引用: {Path.GetFileName(scriptPath)} (Addressables.LoadAssetAsync)");
                        return true;
                    }
                }
                
                // 5. 序列化字段引用（通过[SerializeField]属性）
                // 检查是否有对资源类型的字段声明
                if (IsReferencedBySerializedField(scriptContent, assetPath, fileName))
                {
                    Debug.Log($"资源 {Path.GetFileName(assetPath)} 在代码中被引用: {Path.GetFileName(scriptPath)} (序列化字段)");
                    return true;
                }
                
                // 6. 字符串常量引用（资源路径作为字符串常量）
                if (scriptContent.Contains($"\"{assetPath}\"") || scriptContent.Contains($"'{assetPath}'"))
                {
                    Debug.Log($"资源 {Path.GetFileName(assetPath)} 在代码中被引用: {Path.GetFileName(scriptPath)} (字符串常量)");
                    return true;
                }
                
                // 7. 检查资源是否在注释中被引用（跳过注释）
                // 这里需要更复杂的解析，但为了性能，我们假设注释中的引用不是真正的引用
                
                return false;
            }
            catch (System.Exception)
            {
                return false;
            }
        }
        
        /// 检查资源是否被序列化字段引用
        private bool IsReferencedBySerializedField(string scriptContent, string assetPath, string fileName)
        {
            // 这是一个简化的检查，实际实现可能需要更复杂的解析
            // 检查常见的序列化字段模式
            
            // 1. [SerializeField] private Texture2D myTexture;
            // 2. public Sprite mySprite;
            // 3. [SerializeField] private Material myMaterial;
            
            // 获取文件扩展名以确定资源类型
            string extension = Path.GetExtension(assetPath).ToLower();
            
            // 根据资源类型检查对应的字段声明
            switch (extension)
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".bmp":
                    // 检查Texture2D字段
                    if (scriptContent.Contains("Texture2D") && scriptContent.Contains(fileName))
                        return true;
                    break;
                    
                case ".mat":
                    // 检查Material字段
                    if (scriptContent.Contains("Material") && scriptContent.Contains(fileName))
                        return true;
                    break;
                    
                case ".prefab":
                    // 检查GameObject字段
                    if (scriptContent.Contains("GameObject") && scriptContent.Contains(fileName))
                        return true;
                    break;
                    
                case ".wav":
                case ".mp3":
                case ".ogg":
                    // 检查AudioClip字段
                    if (scriptContent.Contains("AudioClip") && scriptContent.Contains(fileName))
                        return true;
                    break;
            }
            
            return false;
        }
        
        /// 获取Addressables资源地址
        private string GetAddressableAddress(string assetPath)
        {
            #if UNITY_2021_3_OR_NEWER
            try
            {
                // 使用反射获取Addressables地址
                System.Type addressableAssetSettingsType = System.Type.GetType("UnityEditor.AddressableAssets.AddressableAssetSettings, Unity.Addressables.Editor");
                if (addressableAssetSettingsType == null)
                    return null;
                
                var getSettingsMethod = addressableAssetSettingsType.GetMethod("GetDefault", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (getSettingsMethod == null)
                    return null;
                
                var settings = getSettingsMethod.Invoke(null, null);
                if (settings == null)
                    return null;
                
                // 获取资源的GUID
                string guid = AssetDatabase.AssetPathToGUID(assetPath);
                if (string.IsNullOrEmpty(guid))
                    return null;
                
                // 查找资源条目
                var findAssetEntryMethod = settings.GetType().GetMethod("FindAssetEntry", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (findAssetEntryMethod == null)
                    return null;
                
                var assetEntry = findAssetEntryMethod.Invoke(settings, new object[] { guid });
                if (assetEntry == null)
                    return null;
                
                // 获取地址
                var addressProperty = assetEntry.GetType().GetProperty("address", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (addressProperty == null)
                    return null;
                
                return addressProperty.GetValue(assetEntry) as string;
            }
            catch
            {
                return null;
            }
            #else
            return null;
            #endif
        }
        
        /// 获取资源相对于Resources文件夹的路径
        private string GetRelativeResourcePath(string assetPath)
        {
            if (!assetPath.Contains("/Resources/"))
                return null;
                
            int resourcesIndex = assetPath.IndexOf("/Resources/") + 11; // +11 跳过 "/Resources/"
            if (resourcesIndex >= assetPath.Length)
                return null;
                
            string pathInResources = assetPath.Substring(resourcesIndex);
            // 移除文件扩展名（Resources.Load不需要扩展名）
            return Path.Combine(Path.GetDirectoryName(pathInResources), Path.GetFileNameWithoutExtension(pathInResources))
                   .Replace("\\", "/"); // 统一使用正斜杠
        }
        
        /// 获取Resources文件夹相对路径
        private string GetResourcesRelativePath(string assetPath)
        {
            if (!assetPath.Contains("/Resources/"))
                return null;
                
            int resourcesIndex = assetPath.IndexOf("/Resources/");
            if (resourcesIndex < 0)
                return null;
                
            // 获取Resources文件夹及其之后的路径
            string resourcesAndAfter = assetPath.Substring(resourcesIndex);
            
            // 找到Resources文件夹后的第一个斜杠
            int slashAfterResources = resourcesAndAfter.IndexOf('/', 1);
            if (slashAfterResources > 0)
            {
                // 返回Resources文件夹后的路径部分
                return resourcesAndAfter.Substring(slashAfterResources + 1);
            }
            
            return null;
        }
        
        /// 备用检查逻辑（当无法获取构建场景时使用）
        private bool IsResourceUsedFallback(string assetPath)
        {
            // 获取引用此资源的所有资源
            string[] referencingAssets = AssetDatabase.GetDependencies(new string[] { assetPath }, true);
            
            // 如果只有自己引用自己，说明没有被其他资源引用
            if (referencingAssets.Length <= 1)
                return false;
            
            // 检查是否被场景引用
            foreach (string referencingAsset in referencingAssets)
            {
                // 跳过自己
                if (referencingAsset == assetPath)
                    continue;
                    
                // 检查引用资源是否是场景文件
                if (referencingAsset.EndsWith(".unity"))
                    return true;
                    
                // 检查引用资源是否是预制件
                if (referencingAsset.EndsWith(".prefab"))
                    return true;
                    
                // 检查引用资源是否是材质
                if (referencingAsset.EndsWith(".mat"))
                    return true;
                    
                // 检查引用资源是否是ScriptableObject
                if (referencingAsset.EndsWith(".asset"))
                    return true;
            }
            
            // 检查是否被Resources文件夹中的资源引用（这些资源在打包时会被包含）
            if (assetPath.Contains("/Resources/"))
                return true;
                
            // 检查是否被StreamingAssets文件夹中的资源引用
            if (assetPath.Contains("/StreamingAssets/"))
                return true;
                
            // 检查是否被Editor文件夹中的资源引用（编辑器专用资源，打包时不会包含）
            if (assetPath.Contains("/Editor/"))
                return false;
                
            // 默认认为未被使用
            return false;
        }
        
        /// 检查资源A是否引用了资源B
        private bool IsAssetReferencedBy(string assetPathA, string assetPathB)
        {
            if (assetPathA == assetPathB)
                return true;
                
            try
            {
                string[] dependencies = AssetDatabase.GetDependencies(new string[] { assetPathA }, true);
                return dependencies.Contains(assetPathB);
            }
            catch
            {
                return false;
            }
        }

        /// 获取资源类型
        private string GetResourceType(string fileExtension)
        {
            switch (fileExtension)
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".bmp":
                case ".psd":
                case ".tif":
                case ".tiff":
                    return "Texture";
                case ".mat":
                    return "Material";
                case ".fbx":
                case ".obj":
                case ".blend":
                case ".max":
                case ".ma":
                case ".mb":
                    return "Model";
                case ".prefab":
                    return "Prefab";
                case ".anim":
                case ".controller":
                    return "Animation";
                case ".wav":
                case ".mp3":
                case ".ogg":
                case ".aiff":
                    return "Audio";
                case ".asset":
                    return "ScriptableObject";
                default:
                    return "Other";
            }
        }

        /// 选择资源
        private void SelectResource(string resourcePath)
        {
            UnityEngine.Object asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(resourcePath);
            if (asset != null)
            {
                Selection.activeObject = asset;
                EditorGUIUtility.PingObject(asset);
                Debug.Log($"已选择资源: {Path.GetFileName(resourcePath)}");
            }
        }

        /// 删除资源
        private void DeleteResource(string resourcePath)
        {
            // 检查资源是否被引用（使用扫描时收集的依赖信息）
            if (_resourceReferences.ContainsKey(resourcePath))
            {
                var references = _resourceReferences[resourcePath];
                
                // 构建引用列表字符串
                string referenceList = "";
                int showCount = System.Math.Min(references.Count, 5);
                for (int i = 0; i < showCount; i++)
                {
                    referenceList += $"\n  • {references[i]}";
                }
                if (references.Count > 5)
                {
                    referenceList += $"\n  ... 还有 {references.Count - 5} 个引用";
                }
                
                // 显示警告对话框
                EditorUtility.DisplayDialog("无法删除", 
                    $"资源 '{Path.GetFileName(resourcePath)}' 被以下 {references.Count} 个资源引用，无法删除：{referenceList}\n\n" +
                    "删除此资源可能会导致其他资源出现 Missing Reference 错误。", 
                    "确定");
                
                Debug.LogWarning($"无法删除 {resourcePath}，被以下 {references.Count} 个资源引用:");
                foreach (var reference in references)
                {
                    Debug.LogWarning($"  • {reference}");
                }
                
                return;
            }
            
            // 资源没有被引用，可以安全删除
            if (EditorUtility.DisplayDialog("确认删除", 
                $"确定要删除资源 '{Path.GetFileName(resourcePath)}' 吗？\n\n此操作无法撤销。", 
                "删除", "取消"))
            {
                if (AssetDatabase.DeleteAsset(resourcePath))
                {
                    Debug.Log($"已删除资源: {resourcePath}");
                    _unusedResources.Remove(resourcePath);
                    
                    // 更新按类型统计
                    string fileExtension = Path.GetExtension(resourcePath).ToLower();
                    string resourceType = GetResourceType(fileExtension);
                    if (_unusedResourcesByType.ContainsKey(resourceType))
                    {
                        _unusedResourcesByType[resourceType].Remove(resourcePath);
                        if (_unusedResourcesByType[resourceType].Count == 0)
                        {
                            _unusedResourcesByType.Remove(resourceType);
                            _resourceTypeFilters.Remove(resourceType);
                        }
                    }
                    
                    // 从依赖信息中移除
                    _resourceReferences.Remove(resourcePath);
                    
                    // 刷新 AssetDatabase
                    AssetDatabase.Refresh();
                    
                    // 强制重绘窗口
                    if (Parent != null)
                    {
                        Parent.Repaint();
                    }
                }
                else
                {
                    Debug.LogError($"删除资源失败: {resourcePath}");
                }
            }
        }

        /// 选择所有未使用资源
        private void SelectAllUnusedResources()
        {
            List<UnityEngine.Object> assets = new List<UnityEngine.Object>();
            
            foreach (string resourcePath in _unusedResources)
            {
                UnityEngine.Object asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(resourcePath);
                if (asset != null)
                    assets.Add(asset);
            }
            
            if (assets.Count > 0)
            {
                Selection.objects = assets.ToArray();
                EditorGUIUtility.PingObject(assets[0]);
                Debug.Log($"已选择 {assets.Count} 个未使用资源");
            }
            else
            {
                Debug.Log("没有可选择的未使用资源");
            }
        }

        /// 删除所有未使用资源
        private void DeleteAllUnusedResources()
        {
            // 获取筛选后的资源数量
            int filteredCount = GetFilteredResourcesCount();
            if (filteredCount == 0)
            {
                Debug.Log("没有未使用资源可删除");
                return;
            }
            
            if (EditorUtility.DisplayDialog("确认删除所有", 
                $"确定要删除所有 {filteredCount} 个未使用资源吗？\n\n此操作无法撤销。", 
                "删除所有", "取消"))
            {
                int deletedCount = 0;
                int skippedCount = 0;
                List<string> resourcesToDelete = new List<string>();
                List<string> skippedResources = new List<string>();
                
                // 收集需要删除的资源（根据筛选条件）
                foreach (string resourcePath in _unusedResources)
                {
                    string fileExtension = Path.GetExtension(resourcePath).ToLower();
                    string resourceType = GetResourceType(fileExtension);
                    
                    if (_resourceTypeFilters.ContainsKey(resourceType) && _resourceTypeFilters[resourceType])
                    {
                        resourcesToDelete.Add(resourcePath);
                    }
                }
                
                Debug.Log($"准备删除 {resourcesToDelete.Count} 个资源...");
                
                // 显示进度条并删除资源
                int processedCount = 0;
                foreach (string resourcePath in resourcesToDelete)
                {
                    processedCount++;
                    EditorUtility.DisplayProgressBar("删除资源", 
                        $"正在删除 {Path.GetFileName(resourcePath)}... ({processedCount}/{resourcesToDelete.Count})", 
                        (float)processedCount / resourcesToDelete.Count);
                    
                    // 检查资源是否被引用（使用扫描时收集的依赖信息）
                    if (_resourceReferences.ContainsKey(resourcePath))
                    {
                        skippedCount++;
                        skippedResources.Add(resourcePath);
                        
                        // 显示跳过原因
                        var references = _resourceReferences[resourcePath];
                        Debug.LogWarning($"跳过删除 {resourcePath}，被以下 {references.Count} 个资源引用:");
                        int showCount = System.Math.Min(references.Count, 3);
                        for (int i = 0; i < showCount; i++)
                        {
                            Debug.LogWarning($"  • {references[i]}");
                        }
                        if (references.Count > 3)
                        {
                            Debug.LogWarning($"  ... 还有 {references.Count - 3} 个引用");
                        }
                        continue;
                    }
                    
                    // 删除资源
                    if (AssetDatabase.DeleteAsset(resourcePath))
                    {
                        deletedCount++;
                        _unusedResources.Remove(resourcePath);
                        
                        // 更新按类型统计
                        string fileExtension = Path.GetExtension(resourcePath).ToLower();
                        string resourceType = GetResourceType(fileExtension);
                        if (_unusedResourcesByType.ContainsKey(resourceType))
                        {
                            _unusedResourcesByType[resourceType].Remove(resourcePath);
                            if (_unusedResourcesByType[resourceType].Count == 0)
                            {
                                _unusedResourcesByType.Remove(resourceType);
                                _resourceTypeFilters.Remove(resourceType);
                            }
                        }
                        
                        // 从依赖信息中移除
                        _resourceReferences.Remove(resourcePath);
                    }
                }
                
                EditorUtility.ClearProgressBar();
                
                // 刷新 AssetDatabase
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                
                Debug.Log($"删除完成: 成功删除 {deletedCount} 个资源，跳过 {skippedCount} 个被引用的资源");
                
                // 如果有跳过的资源，显示汇总信息
                if (skippedCount > 0)
                {
                    Debug.LogWarning($"共跳过 {skippedCount} 个被引用的资源，详细信息请查看上方日志");
                }
                
                // 强制重绘窗口
                if (Parent != null)
                {
                    Parent.Repaint();
                }
            }
        }

        /// 获取筛选后的资源数量
        private int GetFilteredResourcesCount()
        {
            if (_unusedResources.Count == 0 || _resourceTypeFilters.Count == 0)
                return _unusedResources.Count;
            
            int count = 0;
            foreach (var resourcePath in _unusedResources)
            {
                string fileExtension = Path.GetExtension(resourcePath).ToLower();
                string resourceType = GetResourceType(fileExtension);
                
                if (_resourceTypeFilters.ContainsKey(resourceType) && _resourceTypeFilters[resourceType])
                {
                    count++;
                }
            }
            
            return count;
        }

        /// 根据警告级别获取颜色
        private Color GetWarningColor(PerformanceWarningLevel level)
        {
            switch (level)
            {
                case PerformanceWarningLevel.Critical:
                    return Color.red;
                case PerformanceWarningLevel.Warning:
                    return Color.yellow;
                case PerformanceWarningLevel.Info:
                    return Color.cyan;
                default:
                    return Color.white;
            }
        }

        /// 加载模块显示开关的存档设置
        private void LoadModuleToggleStates()
        {
            string prefix = "VicTools.ScenePerformanceAnalyzer.";
            
            _showSelectedObjectInfo = EditorPrefs.GetBool(prefix + "ShowSelectedObjectInfo", true);
            _showSceneInfo = EditorPrefs.GetBool(prefix + "ShowSceneInfo", true);
            _showMemoryUsage = EditorPrefs.GetBool(prefix + "ShowMemoryUsage", true);
            _showObjectStatistics = EditorPrefs.GetBool(prefix + "ShowObjectStatistics", true);
            _showGlobalIllumination = EditorPrefs.GetBool(prefix + "ShowGlobalIllumination", true);
            _showPerformanceWarnings = EditorPrefs.GetBool(prefix + "ShowPerformanceWarnings", true);
            _showDetailedStatisticsSection = EditorPrefs.GetBool(prefix + "ShowDetailedStatisticsSection", true);
            _showResourceUtilization = EditorPrefs.GetBool(prefix + "ShowResourceUtilization", false);
            _autoRefresh = EditorPrefs.GetBool(prefix + "AutoRefresh", true);
        }

        /// 保存模块显示开关的存档设置
        private void SaveModuleToggleStates()
        {
            string prefix = "VicTools.ScenePerformanceAnalyzer.";
            
            EditorPrefs.SetBool(prefix + "ShowSelectedObjectInfo", _showSelectedObjectInfo);
            EditorPrefs.SetBool(prefix + "ShowSceneInfo", _showSceneInfo);
            EditorPrefs.SetBool(prefix + "ShowMemoryUsage", _showMemoryUsage);
            EditorPrefs.SetBool(prefix + "ShowObjectStatistics", _showObjectStatistics);
            EditorPrefs.SetBool(prefix + "ShowGlobalIllumination", _showGlobalIllumination);
            EditorPrefs.SetBool(prefix + "ShowPerformanceWarnings", _showPerformanceWarnings);
            EditorPrefs.SetBool(prefix + "ShowDetailedStatisticsSection", _showDetailedStatisticsSection);
            EditorPrefs.SetBool(prefix + "ShowResourceUtilization", _showResourceUtilization);
            EditorPrefs.SetBool(prefix + "AutoRefresh", _autoRefresh);
        }

        /// 保存排除列表设置到EditorPrefs
        private void SaveExclusionSettings()
        {
            string prefix = "VicTools.ScenePerformanceAnalyzer.Exclusion.";
            
            // 保存排除路径列表
            string excludedPathsJson = JsonUtility.ToJson(new StringListWrapper(_excludedPaths));
            EditorPrefs.SetString(prefix + "Paths", excludedPathsJson);
            
            // 保存排除模式列表
            string excludedPatternsJson = JsonUtility.ToJson(new StringListWrapper(_excludedPatterns));
            EditorPrefs.SetString(prefix + "Patterns", excludedPatternsJson);
            
            Debug.Log("排除列表设置已保存");
        }

        /// 从EditorPrefs加载排除列表设置
        private void LoadExclusionSettings()
        {
            string prefix = "VicTools.ScenePerformanceAnalyzer.Exclusion.";
            
            // 加载排除路径列表
            string excludedPathsJson = EditorPrefs.GetString(prefix + "Paths", "");
            if (!string.IsNullOrEmpty(excludedPathsJson))
            {
                StringListWrapper wrapper = JsonUtility.FromJson<StringListWrapper>(excludedPathsJson);
                if (wrapper != null && wrapper.list != null)
                {
                    _excludedPaths.Clear();
                    _excludedPaths.AddRange(wrapper.list);
                }
            }
            
            // 加载排除模式列表
            string excludedPatternsJson = EditorPrefs.GetString(prefix + "Patterns", "");
            if (!string.IsNullOrEmpty(excludedPatternsJson))
            {
                StringListWrapper wrapper = JsonUtility.FromJson<StringListWrapper>(excludedPatternsJson);
                if (wrapper != null && wrapper.list != null)
                {
                    _excludedPatterns.Clear();
                    _excludedPatterns.AddRange(wrapper.list);
                }
            }
            
            Debug.Log($"排除列表设置已加载: {_excludedPaths.Count} 个路径, {_excludedPatterns.Count} 个模式");
        }

        /// 检查资源是否在排除列表中
        private bool IsResourceExcluded(string assetPath)
        {
            // 检查路径排除
            foreach (string excludedPath in _excludedPaths)
            {
                if (!string.IsNullOrEmpty(excludedPath) && assetPath.StartsWith(excludedPath))
                {
                    Debug.Log($"资源 {Path.GetFileName(assetPath)} 在排除路径中: {excludedPath}");
                    return true;
                }
            }
            
            // 检查模式排除（通配符）
            foreach (string pattern in _excludedPatterns)
            {
                if (!string.IsNullOrEmpty(pattern) && MatchesWildcardPattern(assetPath, pattern))
                {
                    Debug.Log($"资源 {Path.GetFileName(assetPath)} 匹配排除模式: {pattern}");
                    return true;
                }
            }
            
            return false;
        }

        /// 检查字符串是否匹配通配符模式
        private bool MatchesWildcardPattern(string input, string pattern)
        {
            try
            {
                // 将通配符模式转换为正则表达式
                string regexPattern = "^" + System.Text.RegularExpressions.Regex.Escape(pattern)
                    .Replace("\\*", ".*")
                    .Replace("\\?", ".") + "$";
                
                return System.Text.RegularExpressions.Regex.IsMatch(input, regexPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            catch
            {
                // 如果正则表达式转换失败，使用简单的包含检查
                return input.Contains(pattern);
            }
        }

        /// 添加Project窗口中选中的目录到排除列表
        private void AddSelectedProjectFolderToExclusion()
        {
            // 获取Project窗口中选中的对象
            UnityEngine.Object[] selectedObjects = Selection.GetFiltered<UnityEngine.Object>(SelectionMode.Assets);
            
            if (selectedObjects == null || selectedObjects.Length == 0)
            {
                EditorUtility.DisplayDialog("提示", "请在Project窗口中选择一个或多个目录", "确定");
                return;
            }
            
            int addedCount = 0;
            List<string> addedPaths = new List<string>();
            
            foreach (UnityEngine.Object obj in selectedObjects)
            {
                // 检查选中的对象是否是目录（DefaultAsset类型通常表示文件夹）
                if (obj is DefaultAsset)
                {
                    string assetPath = AssetDatabase.GetAssetPath(obj);
                    
                    // 确保是有效的目录路径
                    if (AssetDatabase.IsValidFolder(assetPath))
                    {
                        // 检查是否已经在排除列表中
                        if (!_excludedPaths.Contains(assetPath))
                        {
                            _excludedPaths.Add(assetPath);
                            addedPaths.Add(assetPath);
                            addedCount++;
                        }
                        else
                        {
                            Debug.Log($"目录已在排除列表中: {assetPath}");
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"选中的对象不是有效目录: {assetPath}");
                    }
                }
                else
                {
                    // 如果不是目录，尝试获取其所在目录
                    string assetPath = AssetDatabase.GetAssetPath(obj);
                    if (!string.IsNullOrEmpty(assetPath))
                    {
                        string directoryPath = Path.GetDirectoryName(assetPath);
                        if (!string.IsNullOrEmpty(directoryPath) && !_excludedPaths.Contains(directoryPath))
                        {
                            _excludedPaths.Add(directoryPath);
                            addedPaths.Add(directoryPath);
                            addedCount++;
                        }
                    }
                }
            }
            
            if (addedCount > 0)
            {
                // 保存设置
                SaveExclusionSettings();
                
                // 显示成功消息
                // string message = $"已添加 {addedCount} 个目录到排除列表:\n\n";
                // foreach (string path in addedPaths)
                // {
                //     message += $"• {path}\n";
                // }
                
                // EditorUtility.DisplayDialog("成功", message, "确定");
                Debug.Log($"已添加 {addedCount} 个目录到排除列表");
            }
            else
            {
                EditorUtility.DisplayDialog("提示", "没有找到可添加的新目录", "确定");
            }
        }
    }

    /// 性能数据类
    [System.Serializable]
    public class PerformanceData
    {
        public int totalObjects;
        public int meshCount;
        public int materialCount;
        public int textureCount;
        public int lightCount;
        public int cameraCount;
        public int particleSystemCount;
        public int colliderCount;
        public int rigidbodyCount;
        public int audioSourceCount;
        public int contributeGICount; // 开启全局光照贡献的模型数量
        public int staticObjectCount; // 静态对象数量
        public int errorObjectCount; // 错误对象数量
        public int totalTriangles;
        public int totalVertices;
        public long textureMemory;
    }

    /// 重要资源类别统计（模型 / 贴图 / 音频 / 视频）
    [System.Serializable]
    public class ResourceCategoryStat
    {
        /// 类别名称
        public string name;
        /// 类别配色（比例条与图例共用）
        public Color color;
        /// 资源数量（去重后的独立资源个数）
        public int count;
        /// 占用体积（字节）
        public long size;
        /// 其中被当前场景引用的资源数量
        public int sceneRefCount;
        /// 资源路径明细（按体积降序），点击色点时用于生成清单窗口
        public List<string> paths = new List<string>();

        public ResourceCategoryStat(string name, Color color, int count, long size, int sceneRefCount,
            List<string> paths)
        {
            this.name = name;
            this.color = color;
            this.count = count;
            this.size = size;
            this.sceneRefCount = sceneRefCount;
            this.paths = paths ?? new List<string>();
        }
    }

    // 资源清单行数据：路径 + 源文件体积 + 引擎运行时内存占用
    public class ResourceListRow
    {
        // 资源路径
        public string path;
        // 资源主资产（供【定位】与【添加】使用）
        public Object asset;
        // 源文件体积（磁盘字节数）
        public long fileSize;
        // 引擎运行时内存占用（字节数，与 Inspector 的 Size 同口径）
        public long memorySize;
    }

    /// 性能警告类
    [System.Serializable]
    public class PerformanceWarning
    {
        public string title;
        public string message;
        public PerformanceWarningLevel level;

        public PerformanceWarning(string title, string message, PerformanceWarningLevel level)
        {
            this.title = title;
            this.message = message;
            this.level = level;
        }
    }

    /// 性能警告级别
    public enum PerformanceWarningLevel
    {
        Info,
        Warning,
        Critical
    }

    /// 资源缓存条目 - 智能缓存系统的核心数据结构
    internal class ResourceCacheEntry
    {
        /// 资源是否被使用
        public bool IsUsed { get; set; }
        
        /// 缓存创建时间
        public float CreationTime { get; set; }
        
        /// 资源文件最后修改时间（用于检测文件变更）
        public System.DateTime FileLastWriteTime { get; set; }
        
        /// 检查缓存是否过期
        public bool IsExpired(float currentTime)
        {
            return (currentTime - CreationTime) > ScenePerformanceAnalyzer.CACHE_EXPIRY_TIME;
        }
        
        /// 文件是否已修改（需要重新检查）
        public bool IsFileModified(string assetPath)
        {
            try
            {
                if (!System.IO.File.Exists(assetPath))
                    return true; // 文件不存在，需要重新检查
                    
                System.DateTime currentFileTime = System.IO.File.GetLastWriteTime(assetPath);
                return currentFileTime != FileLastWriteTime;
            }
            catch
            {
                return true; // 如果无法获取文件时间，假设文件已修改
            }
        }
        
        /// 创建新的缓存条目
        public static ResourceCacheEntry Create(bool isUsed, string assetPath)
        {
            System.DateTime fileTime = System.DateTime.MinValue;
            try
            {
                if (System.IO.File.Exists(assetPath))
                {
                    fileTime = System.IO.File.GetLastWriteTime(assetPath);
                }
            }
            catch
            {
                // 忽略异常，使用默认时间
            }
            
            return new ResourceCacheEntry
            {
                IsUsed = isUsed,
                CreationTime = UnityEngine.Time.realtimeSinceStartup,
                FileLastWriteTime = fileTime
            };
        }
    }

    /// 字符串列表包装器 - 用于JSON序列化
    [System.Serializable]
    public class StringListWrapper
    {
        public List<string> list;
        
        public StringListWrapper() { }
        
        public StringListWrapper(List<string> list)
        {
            this.list = list;
        }
    }
}

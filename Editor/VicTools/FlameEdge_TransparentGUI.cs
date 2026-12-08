// FlameEdge_TransparentGUI 1.0 - 描边描边shader的GUI控制脚本
// 1.0 初始版本

using UnityEngine;
using UnityEditor;
using System.IO;
using VicTools;

public class FlameEdge_TransparentGUI : ShaderGUI
{
    private MaterialEditor m_MaterialEditor;
    private MaterialProperty[] m_Properties;

    // 缓存属性
    private MaterialProperty baseMap;
    private MaterialProperty noiseTex;
    private MaterialProperty flameColor;
    private MaterialProperty flameWidth;
    private MaterialProperty flameTongue;
    private MaterialProperty innerLick;
    private MaterialProperty glow;
    private MaterialProperty flameSpeed;
    private MaterialProperty noiseScale;
    private MaterialProperty noiseStretch;
    private MaterialProperty warpStrength;
    private MaterialProperty warpFreq;
    private MaterialProperty warpDetail;
    private MaterialProperty noiseTexInfluence;
    private MaterialProperty softness;
    private MaterialProperty alphaThreshold;
    private MaterialProperty grayscale;
    private MaterialProperty contrast;
    private MaterialProperty brightness;
    private MaterialProperty rimDarken;

    // 存档路径
    private const string SAVE_FOLDER = "Library/VicTools/FlameEdge/";

    public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
    {
        m_MaterialEditor = materialEditor;
        m_Properties = properties;

        // 查找所有属性
        FindProperties();

        // 绘制存档/读档/重置按钮
        DrawArchiveButtons();

        EditorGUILayout.Space(10);

        // 绘制各个分组
        DrawRenderSettings();
        EditorGUILayout.Space(5);
        DrawBaseProperties();
        EditorGUILayout.Space(5);
        DrawFlameShape();
        EditorGUILayout.Space(5);
        DrawFlameAnimation();
    }

    private void FindProperties()
    {
        baseMap = FindProperty("_BaseMap", m_Properties, false);
        noiseTex = FindProperty("_NoiseTex", m_Properties, false);
        flameColor = FindProperty("_FlameColor", m_Properties, false);
        flameWidth = FindProperty("_FlameWidth", m_Properties, false);
        flameTongue = FindProperty("_FlameTongue", m_Properties, false);
        innerLick = FindProperty("_InnerLick", m_Properties, false);
        glow = FindProperty("_Glow", m_Properties, false);
        flameSpeed = FindProperty("_FlameSpeed", m_Properties, false);
        noiseScale = FindProperty("_NoiseScale", m_Properties, false);
        noiseStretch = FindProperty("_NoiseStretch", m_Properties, false);
        warpStrength = FindProperty("_WarpStrength", m_Properties, false);
        warpFreq = FindProperty("_WarpFreq", m_Properties, false);
        warpDetail = FindProperty("_WarpDetail", m_Properties, false);
        noiseTexInfluence = FindProperty("_NoiseTexInfluence", m_Properties, false);
        softness = FindProperty("_Softness", m_Properties, false);
        alphaThreshold = FindProperty("_AlphaThreshold", m_Properties, false);
        grayscale = FindProperty("_Grayscale", m_Properties, false);
        contrast = FindProperty("_Contrast", m_Properties, false);
        brightness = FindProperty("_Brightness", m_Properties, false);
        rimDarken = FindProperty("_RimDarken", m_Properties, false);
    }

    private void DrawArchiveButtons()
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(HeaderStyle.Rich("全局设置", HeaderStyle.HeaderTitle), EditorStyle.Get.BoldLabelRichStyle);

        // 添加存档按钮
        GUI.backgroundColor = new Color(0.3f, 0.8f, 1.0f); // 蓝色背景
        if (GUILayout.Button("存档", GUILayout.Width(50)))
        {
            EditorApplication.delayCall += SaveParameters;
        }

        // 添加读档按钮
        GUI.backgroundColor = new Color(0.5f, 1.0f, 0.5f); // 绿色背景
        if (GUILayout.Button("读档 ▾", GUILayout.Width(55)))
        {
            ShowLoadDropdown();
        }

        // 添加重置按钮
        GUI.backgroundColor = new Color(1.0f, 0.8f, 0.3f); // 黄色背景
        if (GUILayout.Button("重置参数", GUILayout.Width(60)))
        {
            EditorApplication.delayCall += ResetParameters;
        }

        // 预设下拉菜单
        GUI.backgroundColor = new Color(0.9f, 0.7f, 1.0f);
        if (GUILayout.Button("预设 ▾", GUILayout.Width(55)))
        {
            ShowPresetDropdown();
        }
        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();
    }

    private void ShowLoadDropdown()
    {
        Material material = m_MaterialEditor.target as Material;
        if (material == null || material.shader == null) return;

        string shaderName = material.shader.name.Replace("/", "_");
        string folderPath = SAVE_FOLDER + shaderName;

        if (!Directory.Exists(folderPath))
            Directory.CreateDirectory(folderPath);

        string[] files = Directory.GetFiles(folderPath, "*.json");
        GenericMenu menu = new GenericMenu();

        if (files.Length == 0)
        {
            menu.AddDisabledItem(new GUIContent("（无存档）"));
        }
        else
        {
            foreach (string file in files)
            {
                string fileName = Path.GetFileNameWithoutExtension(file);
                string filePath = file;
                menu.AddItem(new GUIContent(fileName), false, () =>
                {
                    EditorApplication.delayCall += () => LoadPresetFile(filePath);
                });
            }
        }
        menu.ShowAsContext();
    }

    private void ShowPresetDropdown()
    {
        Material material = m_MaterialEditor.target as Material;
        if (material == null || material.shader == null) return;

        string shaderName = material.shader.name.Replace("/", "_");
        string folderPath = "Packages/com.youdoo.victools/Runtime/Shaders~/" + shaderName;

        if (!Directory.Exists(folderPath))
            Directory.CreateDirectory(folderPath);

        string[] files = Directory.GetFiles(folderPath, "*.json");
        GenericMenu menu = new GenericMenu();

        if (files.Length == 0)
        {
            menu.AddDisabledItem(new GUIContent("（无预设存档）"));
        }
        else
        {
            foreach (string file in files)
            {
                string fileName = Path.GetFileNameWithoutExtension(file);
                string filePath = file;
                menu.AddItem(new GUIContent(fileName), false, () =>
                {
                    EditorApplication.delayCall += () => LoadPresetFile(filePath);
                });
            }
        }
        menu.ShowAsContext();
    }

    private void LoadPresetFile(string filePath)
    {
        if (!File.Exists(filePath)) return;

        Material material = m_MaterialEditor.target as Material;
        if (material == null) return;

        string json = File.ReadAllText(filePath);
        bool hasTexData = json.Contains("\"path\":");
        HeaderStyle.LoadTextureChoice choice = hasTexData
            ? HeaderStyle.ShowLoadTextureDialog()
            : new HeaderStyle.LoadTextureChoice(false, false);

        Undo.RecordObject(material, "Load FlameEdge Preset");

        var lines = json.Split(new[] { '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries);
        for (int li = 0; li < lines.Length; li++)
        {
            string line = lines[li].Trim().TrimEnd(',');
            int colonIdx = line.IndexOf(':');
            if (colonIdx < 0) continue;

            string key = line.Substring(0, colonIdx).Trim().Trim('"');
            string value = line.Substring(colonIdx + 1).Trim();

            if (value.StartsWith("{"))
            {
                // 纹理类型：跨行读到闭合括号
                string texJson = value;
                while (!texJson.Contains("}") && li + 1 < lines.Length) { li++; texJson += lines[li]; }

                if (!material.HasProperty(key)) continue;

                bool isMainTex = HeaderStyle.IsMainTexture(key);
                bool doLoad = choice.LoadTextures && (!isMainTex || choice.LoadMainTex);
                if (doLoad)
                {
                    string texPath = ExtractJsonString(texJson, "path");
                    if (!string.IsNullOrEmpty(texPath))
                    {
                        Texture tex = AssetDatabase.LoadAssetAtPath<Texture>(texPath);
                        if (tex != null) material.SetTexture(key, tex);
                    }
                    else
                    {
                        material.SetTexture(key, null);
                    }
                }

                // Tiling/Offset 始终读取
                float[] tiling = ExtractJsonFloatArray(texJson, "tiling");
                float[] offset = ExtractJsonFloatArray(texJson, "offset");
                if (tiling != null && tiling.Length >= 2) material.SetTextureScale(key, new Vector2(tiling[0], tiling[1]));
                if (offset != null && offset.Length >= 2) material.SetTextureOffset(key, new Vector2(offset[0], offset[1]));
            }
            else if (value.StartsWith("["))
            {
                value = value.Trim('[', ']');
                string[] values = value.Split(',');

                if (values.Length == 4 && material.HasProperty(key))
                {
                    Vector4 vec = new Vector4(
                        float.Parse(values[0].Trim()), float.Parse(values[1].Trim()),
                        float.Parse(values[2].Trim()), float.Parse(values[3].Trim()));
                    Shader shader = material.shader;
                    int propIndex = shader.FindPropertyIndex(key);
                    if (propIndex >= 0)
                    {
                        var propType = shader.GetPropertyType(propIndex);
                        if (propType == UnityEngine.Rendering.ShaderPropertyType.Color)
                            material.SetColor(key, new Color(vec.x, vec.y, vec.z, vec.w));
                        else
                            material.SetVector(key, vec);
                    }
                }
            }
            else
            {
                if (material.HasProperty(key) && float.TryParse(value, out float floatValue))
                    material.SetFloat(key, floatValue);
            }
        }

        EditorUtility.SetDirty(material);
        m_MaterialEditor?.Repaint();
        SceneView.RepaintAll();
    }

    private static string ExtractJsonString(string json, string key)
    {
        string pattern = "\"" + key + "\": \"";
        int start = json.IndexOf(pattern);
        if (start < 0) return null;
        start += pattern.Length;
        int end = json.IndexOf('"', start);
        return end < 0 ? null : json.Substring(start, end - start);
    }

    private static float[] ExtractJsonFloatArray(string json, string key)
    {
        string pattern = "\"" + key + "\": [";
        int start = json.IndexOf(pattern);
        if (start < 0) return null;
        start += pattern.Length;
        int end = json.IndexOf(']', start);
        if (end < 0) return null;
        string[] parts = json.Substring(start, end - start).Split(',');
        float[] result = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!float.TryParse(parts[i].Trim(), out result[i])) return null;
        return result;
    }

    private void DrawRenderSettings()
    {
        EditorGUILayout.LabelField(HeaderStyle.Rich("1 ▌渲染设置", HeaderStyle.Render), EditorStyle.Get.BoldLabelRichStyle);

        if (alphaThreshold != null)
            m_MaterialEditor.ShaderProperty(alphaThreshold, new GUIContent("Alpha阈值",
                "判定主体内外的 alpha 阈值。alpha > 此值的像素算主体内部。\n主纹理为硬边（alpha 只有 0/1）时任意值均可；柔边贴图建议降到 0.5 左右。"));
        if (grayscale != null)
            m_MaterialEditor.ShaderProperty(grayscale, new GUIContent("主体去色",
                "主体灰度化程度。0 = 保留原色，1 = 完全黑白。"));
        if (contrast != null)
            m_MaterialEditor.ShaderProperty(contrast, new GUIContent("主体对比度",
                "主体明暗对比。1 = 原样，越大对比越强。"));
        if (brightness != null)
            m_MaterialEditor.ShaderProperty(brightness, new GUIContent("主体亮度",
                "主体整体亮度倍数。1 = 原样。"));
        if (rimDarken != null)
            m_MaterialEditor.ShaderProperty(rimDarken, new GUIContent("边缘压暗",
                "主体轮廓边缘压暗强度，让黄边更突出。0 = 不压暗，1 = 边缘最暗。"));
    }

    private void DrawBaseProperties()
    {
        EditorGUILayout.LabelField(HeaderStyle.Rich("2 ▌基础属性", HeaderStyle.Base), EditorStyle.Get.BoldLabelRichStyle);

        if (baseMap != null)
            m_MaterialEditor.TextureProperty(baseMap, "主贴图");

        if (noiseTex != null)
        {
            m_MaterialEditor.TextureProperty(noiseTex, "噪声贴图");
            EditorGUILayout.HelpBox("噪声贴图叠加在程序噪声上，增强火舌细节，推荐低频噪声纹理", MessageType.Info);
        }

        if (flameColor != null)
            HeaderStyle.ShaderProperty(m_MaterialEditor, flameColor, "描边颜色", HeaderStyle.Lighting);
    }

    private void DrawFlameShape()
    {
        EditorGUILayout.LabelField(HeaderStyle.Rich("3 ▌描边形状", HeaderStyle.Lighting), EditorStyle.Get.BoldLabelRichStyle);

        if (flameWidth != null)
            m_MaterialEditor.ShaderProperty(flameWidth, new GUIContent("描边厚度",
                "基础描边厚度（UV 空间）。越大黄边越宽。"));
        if (flameTongue != null)
            m_MaterialEditor.ShaderProperty(flameTongue, new GUIContent("火舌长度",
                "火舌伸长/尖锐度。越大火舌伸得越长越参差。"));
        if (innerLick != null)
            m_MaterialEditor.ShaderProperty(innerLick, new GUIContent("向内舔舐",
                "描边向内覆盖到角色身上的量（如头顶火苗）。"));
        if (glow != null)
            m_MaterialEditor.ShaderProperty(glow, new GUIContent("外侧余辉",
                "轮廓外的淡余辉强度，让轮廓不生硬。0 = 关闭。"));
    }

    private void DrawFlameAnimation()
    {
        EditorGUILayout.LabelField(HeaderStyle.Rich("4 ▌描边动画", HeaderStyle.Sparkle), EditorStyle.Get.BoldLabelRichStyle);

        if (flameSpeed != null)
            DrawVector4Compact(flameSpeed, "描边速度",
                "xy: 描边滚动方向与速度（负值反向滚动）。\nz、w: 备用，当前未参与计算。");
        if (noiseScale != null)
            m_MaterialEditor.ShaderProperty(noiseScale, new GUIContent("噪声密度",
                "描边噪声的整体密度，越大火舌越细碎。"));
        if (noiseStretch != null)
            m_MaterialEditor.ShaderProperty(noiseStretch, new GUIContent("噪声纵向拉伸",
                "噪声在 Y 方向的拉伸倍率，越大火舌越细长。"));
        if (warpStrength != null)
            m_MaterialEditor.ShaderProperty(warpStrength, new GUIContent("边缘扭曲强度",
                "噪声对描边轮廓的扭曲幅度，让边缘持续起伏，打破死板静止。0 = 关闭扭曲。\n只作用于描边通道，源透明底图不会被扭曲。"));
        if (warpFreq != null)
            m_MaterialEditor.ShaderProperty(warpFreq, new GUIContent("边缘扭曲频率",
                "低频大尺度起伏的频率，越大边缘弯曲越细密。"));
        if (warpDetail != null)
            m_MaterialEditor.ShaderProperty(warpDetail, new GUIContent("边缘扭曲细节",
                "中频细碎起伏的强度。与低频场频率、漂移方向都不同，两者叠加形成层次感。"));
        if (noiseTexInfluence != null)
            m_MaterialEditor.ShaderProperty(noiseTexInfluence, new GUIContent("噪声贴图影响",
                "噪声贴图叠加进程序噪声的强度。"));
        if (softness != null)
            m_MaterialEditor.ShaderProperty(softness, new GUIContent("边缘硬度",
                "描边边缘软硬。越小边缘越锐利，越大越柔和。"));
    }

    /// 紧凑绘制 Vector4 属性：单行 label + X/Y/Z/W。
    /// Unity 内置的 Vector4 drawer 控件高度为两行，在材质面板里会表现为参数行下方多出一截空白，
    /// 这里改为手绘单行，保证与其它参数行对齐且中间无空隙。
    private void DrawVector4Compact(MaterialProperty prop, string label, string tooltip)
    {
        if (prop == null) return;

        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(new GUIContent(label, tooltip),
                GUILayout.Width(Mathf.Max(40f, EditorGUIUtility.labelWidth - 2f)));

            Vector4 v = prop.vectorValue;

            EditorGUI.BeginChangeCheck();
            float x = EditorGUILayout.FloatField(v.x);
            float y = EditorGUILayout.FloatField(v.y);
            float z = EditorGUILayout.FloatField(v.z);
            float w = EditorGUILayout.FloatField(v.w);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObjects(m_MaterialEditor.targets, "Set " + prop.name);
                prop.vectorValue = new Vector4(x, y, z, w);
                foreach (Object t in m_MaterialEditor.targets)
                    EditorUtility.SetDirty(t);
            }
        }
    }

    // 存档功能 - 使用文件选择对话框
    private void SaveParameters()
    {
        Material material = m_MaterialEditor.target as Material;
        if (material == null || material.shader == null) return;

        string shaderName = material.shader.name.Replace("/", "_");
        string defaultPath = SAVE_FOLDER + shaderName;

        // 确保目录存在
        if (!Directory.Exists(defaultPath))
            Directory.CreateDirectory(defaultPath);

        // 弹出文件保存对话框
        string presetPath = EditorUtility.SaveFilePanel(
            "保存描边材质参数",
            defaultPath,
            "FlameEdgePreset",
            "json"
        );

        if (string.IsNullOrEmpty(presetPath)) return;

        // 构建JSON
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.AppendLine("{");

        AppendColor(sb, "_FlameColor", flameColor, material);
        AppendFloat(sb, "_FlameWidth", flameWidth, material);
        AppendFloat(sb, "_FlameTongue", flameTongue, material);
        AppendFloat(sb, "_InnerLick", innerLick, material);
        AppendFloat(sb, "_Glow", glow, material);
        AppendVector(sb, "_FlameSpeed", flameSpeed, material);
        AppendFloat(sb, "_NoiseScale", noiseScale, material);
        AppendFloat(sb, "_NoiseStretch", noiseStretch, material);
        AppendFloat(sb, "_WarpStrength", warpStrength, material);
        AppendFloat(sb, "_WarpFreq", warpFreq, material);
        AppendFloat(sb, "_WarpDetail", warpDetail, material);
        AppendFloat(sb, "_NoiseTexInfluence", noiseTexInfluence, material);
        AppendFloat(sb, "_Softness", softness, material);
        AppendFloat(sb, "_AlphaThreshold", alphaThreshold, material);
        AppendFloat(sb, "_Grayscale", grayscale, material);
        AppendFloat(sb, "_Contrast", contrast, material);
        AppendFloat(sb, "_Brightness", brightness, material);
        AppendFloat(sb, "_RimDarken", rimDarken, material);

        if (material.HasProperty("_BaseMap"))
        {
            Texture tex = material.GetTexture("_BaseMap");
            string texPath = tex != null ? AssetDatabase.GetAssetPath(tex).Replace("\\", "/") : "";
            Vector2 scale = material.GetTextureScale("_BaseMap");
            Vector2 offset = material.GetTextureOffset("_BaseMap");
            sb.AppendLine(",");
            sb.Append($"  \"_BaseMap\": {{\"path\": \"{texPath}\", \"tiling\": [{scale.x}, {scale.y}], \"offset\": [{offset.x}, {offset.y}]}}");
        }

        if (material.HasProperty("_NoiseTex"))
        {
            Texture tex = material.GetTexture("_NoiseTex");
            string texPath = tex != null ? AssetDatabase.GetAssetPath(tex).Replace("\\", "/") : "";
            Vector2 scale = material.GetTextureScale("_NoiseTex");
            Vector2 offset = material.GetTextureOffset("_NoiseTex");
            sb.AppendLine(",");
            sb.Append($"  \"_NoiseTex\": {{\"path\": \"{texPath}\", \"tiling\": [{scale.x}, {scale.y}], \"offset\": [{offset.x}, {offset.y}]}}");
        }

        sb.AppendLine();
        sb.AppendLine("}");

        // 保存到文件
        File.WriteAllText(presetPath, sb.ToString());
    }

    // 重置功能
    private void ResetParameters()
    {
        if (!EditorUtility.DisplayDialog("重置参数", "确定要重置所有参数到默认值吗？", "确定", "取消"))
            return;

        Material material = m_MaterialEditor.target as Material;
        if (material == null) return;

        // 记录撤销操作
        Undo.RecordObject(material, "Reset FlameEdge Material Parameters");

        SetColor(flameColor, material, new Color(1.8f, 1.35f, 0.02f, 1.0f));
        SetFloat(flameWidth, material, 0.108f);
        SetFloat(flameTongue, material, 0.26f);
        SetFloat(innerLick, material, 0.023f);
        SetFloat(glow, material, 0.0f);
        SetVector(flameSpeed, material, new Vector4(-2.1f, -6.95f, 0.0f, 0.0f));
        SetFloat(noiseScale, material, 8.9f);
        SetFloat(noiseStretch, material, 2.9f);
        SetFloat(warpStrength, material, 0.4f);
        SetFloat(warpFreq, material, 4.0f);
        SetFloat(warpDetail, material, 1.0f);
        SetFloat(noiseTexInfluence, material, 0.511f);
        SetFloat(softness, material, 0.0617f);
        SetFloat(alphaThreshold, material, 0.904f);
        SetFloat(grayscale, material, 0.0f);
        SetFloat(contrast, material, 1.733f);
        SetFloat(brightness, material, 0.893f);
        SetFloat(rimDarken, material, 0.0f);

        // 重置贴图的Tiling和Offset
        if (material.HasProperty("_BaseMap"))
        {
            material.SetTextureScale("_BaseMap", Vector2.one);
            material.SetTextureOffset("_BaseMap", Vector2.zero);
        }
        if (material.HasProperty("_NoiseTex"))
        {
            material.SetTextureScale("_NoiseTex", Vector2.one);
            material.SetTextureOffset("_NoiseTex", Vector2.zero);
        }

        EditorUtility.SetDirty(material);
        EditorUtility.DisplayDialog("重置成功", "所有参数已重置为默认值", "确定");
    }

    // JSON构建辅助方法
    private void AppendFloat(System.Text.StringBuilder sb, string name, MaterialProperty prop, Material material, bool addComma = true)
    {
        if (prop != null && material.HasProperty(name))
        {
            sb.Append($"  \"{name}\": {material.GetFloat(name)}");
            if (addComma) sb.Append(",");
            sb.AppendLine();
        }
    }

    private void AppendColor(System.Text.StringBuilder sb, string name, MaterialProperty prop, Material material, bool addComma = true)
    {
        if (prop != null && material.HasProperty(name))
        {
            Color c = material.GetColor(name);
            sb.Append($"  \"{name}\": [{c.r}, {c.g}, {c.b}, {c.a}]");
            if (addComma) sb.Append(",");
            sb.AppendLine();
        }
    }

    private void AppendVector(System.Text.StringBuilder sb, string name, MaterialProperty prop, Material material, bool addComma = true)
    {
        if (prop != null && material.HasProperty(name))
        {
            Vector4 v = material.GetVector(name);
            sb.Append($"  \"{name}\": [{v.x}, {v.y}, {v.z}, {v.w}]");
            if (addComma) sb.Append(",");
            sb.AppendLine();
        }
    }

    private void SetFloat(MaterialProperty prop, Material material, float value)
    {
        if (prop != null)
            material.SetFloat(prop.name, value);
    }

    private void SetColor(MaterialProperty prop, Material material, Color value)
    {
        if (prop != null)
            material.SetColor(prop.name, value);
    }

    private void SetVector(MaterialProperty prop, Material material, Vector4 value)
    {
        if (prop != null)
            material.SetVector(prop.name, value);
    }
}

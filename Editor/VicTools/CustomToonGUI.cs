// Custom/Toon ShaderGUI - 分组显示 + 存档/读档功能
using UnityEngine;
using UnityEditor;
using VicTools;

public class CustomToonGUI : ShaderGUI
{
    // "仅非主纹理"读档选项下要排除的纹理属性名集合（CustomToonGUI 专用）。
    // 合并 HeaderStyle.MainTexturePropertyNames（_BaseMap / _MainTex）共用部分，
    // 再追加 Toon 专用 _BumpMap（法线贴图）。
    // _BumpMap 与 _BumpScale 强绑定，切换它会改变表面光照的明暗交界线 / 边缘光等所有依赖法线的效果，
    // 所以"仅非主纹理"选项下应保留当前设置，不从存档恢复。
    private static readonly System.Collections.Generic.HashSet<string> ToonMainTexturePropertyNames =
        new System.Collections.Generic.HashSet<string>(HeaderStyle.MainTexturePropertyNames)
        {
            "_BumpMap"
        };

    public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
    {
        Material material = materialEditor.target as Material;

        // ── 存档 / 读档 ──
        DrawPresetBar(material);

        // ── 基础设置 ──
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(HeaderStyle.Rich("1 ▌基础设置", HeaderStyle.Base), EditorStyle.Get.BoldLabelRichStyle);
        var receiveShadows = FindProperty("_ReceiveShadows", properties);
        materialEditor.ShaderProperty(receiveShadows, "自身阴影");
        // 阴影不透明度：仅在接收阴影时有效
        var shadowOpacity = FindProperty("_ShadowOpacity", properties, false);
        if (shadowOpacity != null && receiveShadows.floatValue > 0.5f)
        {
            EditorGUI.indentLevel++;
            materialEditor.RangeProperty(shadowOpacity, "阴影不透明度");
            EditorGUI.indentLevel--;
            // ── 优化软阴影（仅自身阴影开启时生效）──
            var useSoftShadow = FindProperty("_UseSoftShadow", properties, false);
            if (useSoftShadow != null)
            {
                materialEditor.ShaderProperty(useSoftShadow, "使用优化软阴影");
                if (useSoftShadow.floatValue > 0.5f)
                {
                    var softness = FindProperty("_Softness", properties, false);
                    if (softness != null)
                    {
                        EditorGUI.indentLevel++;
                        materialEditor.RangeProperty(softness, "阴影柔化半径");
                        EditorGUI.indentLevel--;
                    }
                }
            }
        }


        // 显式同步关键字（读档 / 脚本改值后 keyword 可能与属性值不一致）
        SyncMaterialKeywords(material);

        // ── 基础颜色 ──
        HeaderStyle.ShaderProperty(materialEditor, FindProperty("_BaseColor", properties), "2 ▌基础颜色", HeaderStyle.Base);
        materialEditor.TexturePropertySingleLine(new GUIContent("主贴图"), FindProperty("_BaseMap", properties));
        materialEditor.TextureScaleOffsetProperty(FindProperty("_BaseMap", properties));
        materialEditor.ShaderProperty(FindProperty("_AmbientColor", properties), "环境光颜色");

        // ── 法线 ──
        EditorGUILayout.Space(6);
        var useNormalMap = FindProperty("_UseNormalMap", properties);
        HeaderStyle.ShaderProperty(materialEditor, useNormalMap, "3 ▌使用法线贴图", HeaderStyle.Base);
        if (useNormalMap.floatValue > 0.5f)
        {
            EditorGUI.indentLevel++;
            materialEditor.TexturePropertySingleLine(new GUIContent("法线贴图"), FindProperty("_BumpMap", properties));
            materialEditor.ShaderProperty(FindProperty("_BumpScale", properties), "法线强度");
            EditorGUI.indentLevel--;
        }

        // ── 高光 ──
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(HeaderStyle.Rich("4 ▌高光", HeaderStyle.Lighting), EditorStyle.Get.BoldLabelRichStyle);
        materialEditor.ShaderProperty(FindProperty("_SpecularColor", properties), "高光颜色");
        materialEditor.ShaderProperty(FindProperty("_Glossiness", properties), "光滑度");

        // ── 明暗交界线 ──
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(HeaderStyle.Rich("5 ▌明暗交界线", HeaderStyle.Lighting), EditorStyle.Get.BoldLabelRichStyle);
        materialEditor.ShaderProperty(FindProperty("_ToonSteps", properties), "段数 (1=硬切)");
        materialEditor.ShaderProperty(FindProperty("_ToonSmooth", properties), "段间柔化");
        materialEditor.ShaderProperty(FindProperty("_ToonOffset", properties), "明暗偏移");
        materialEditor.ShaderProperty(FindProperty("_ToonCompression", properties), "明暗压缩");
        materialEditor.ShaderProperty(FindProperty("_ToonContrast", properties), "明暗对比");

        // ── 亮部边缘光 ──
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(HeaderStyle.Rich("6 ▌亮部边缘光 (Rim)", HeaderStyle.Fresnel), EditorStyle.Get.BoldLabelRichStyle);
        materialEditor.ShaderProperty(FindProperty("_RimColor", properties), "边缘光颜色");
        materialEditor.ShaderProperty(FindProperty("_RimAmount", properties), "边缘光范围");
        materialEditor.ShaderProperty(FindProperty("_RimThreshold", properties), "边缘光阈值");

        // ── 暗部边缘光 ──
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(HeaderStyle.Rich("7 ▌暗部边缘光", HeaderStyle.Fresnel), EditorStyle.Get.BoldLabelRichStyle);
        materialEditor.ShaderProperty(FindProperty("_DarkRimColor", properties), "暗部边缘光颜色");
        materialEditor.ShaderProperty(FindProperty("_DarkRimAmount", properties), "暗部边缘光范围");
        materialEditor.ShaderProperty(FindProperty("_DarkRimThreshold", properties), "暗部边缘光阈值");

        // ── 自发光 ──
        EditorGUILayout.Space(6);
        var useEmissionMap = FindProperty("_UseEmissionMap", properties);
        HeaderStyle.ShaderProperty(materialEditor, useEmissionMap, "8 ▌启用自发光贴图", HeaderStyle.Base);
        if (useEmissionMap.floatValue > 0.5f)
        {
            EditorGUI.indentLevel++;
            materialEditor.ShaderProperty(FindProperty("_EmissionColor", properties), "自发光颜色");
            materialEditor.TexturePropertySingleLine(new GUIContent("自发光贴图"), FindProperty("_EmissionMap", properties));
            materialEditor.ShaderProperty(FindProperty("_EmissionScale", properties), "自发光强度");
            EditorGUI.indentLevel--;
        }
    }

    // ═══════════════════════════════════════════
    //  关键字同步
    // ═══════════════════════════════════════════

    /// <summary>
    /// 按属性值精确同步 shader 关键字。
    /// <para>Unity 通常会自动处理 [Toggle] 属性的 keyword，但读档 / 脚本改值后 keyword 可能与属性值不一致，
    /// 显式同步可避免"参数改了没反应"。</para>
    /// </summary>
    private void SyncMaterialKeywords(Material mat)
    {
        if (mat == null || mat.shader == null) return;

        void SyncToggle(string prop, string keyword)
        {
            if (!mat.HasProperty(prop)) return;
            if (mat.GetFloat(prop) > 0.5f) mat.EnableKeyword(keyword);
            else mat.DisableKeyword(keyword);
        }

        SyncToggle("_ReceiveShadows", "_RECEIVE_SHADOWS");
        SyncToggle("_UseSoftShadow", "_USESOFTSHADOW");
        SyncToggle("_UseNormalMap", "_NORMALMAP");
        SyncToggle("_UseEmissionMap", "_USEEMISSIONMAP");
    }

    // ═══════════════════════════════════════════
    //  存档 / 读档
    // ═══════════════════════════════════════════
    private void DrawPresetBar(Material material)
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.BeginHorizontal();
        GUI.backgroundColor = new Color(0.5f, 0.9f, 0.6f);
        bool doSave = GUILayout.Button("存档", GUILayout.Height(22));
        GUI.backgroundColor = new Color(0.5f, 0.75f, 1f);
        bool doLoad = GUILayout.Button("读档 ▾", GUILayout.Height(22));
        GUI.backgroundColor = new Color(0.9f, 0.7f, 1.0f);
        bool doPreset = GUILayout.Button("预设 ▾", GUILayout.Height(22));
        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space(4);

        if (doSave) { SavePreset(material); GUIUtility.ExitGUI(); }
        if (doLoad) { ShowLoadDropdown(material); }
        if (doPreset) { ShowPresetDropdown(material); }
    }

    private void ShowLoadDropdown(Material material)
    {
        string dir = GetPresetDir(material);
        string[] files = System.IO.Directory.GetFiles(dir, "*.json");
        GenericMenu menu = new GenericMenu();

        if (files.Length == 0)
        {
            menu.AddDisabledItem(new GUIContent("（无存档）"));
        }
        else
        {
            foreach (string file in files)
            {
                string fileName = System.IO.Path.GetFileNameWithoutExtension(file);
                string filePath = file;
                Material mat = material;
                menu.AddItem(new GUIContent(fileName), false, () =>
                {
                    EditorApplication.delayCall += () => LoadPresetFile(mat, filePath);
                });
            }
        }
        menu.ShowAsContext();
    }

    private void ShowPresetDropdown(Material material)
    {
        string shaderName = material.shader.name.Replace("/", "_");
        string folderPath = "Packages/com.youdoo.victools/Runtime/Shaders~/" + shaderName;
        // v3.4 迁移：旧 Runtime/Shaders/<shaderName>/ → Runtime/Shaders~/<shaderName>/（AssetDatabase.MoveAsset 同步 .meta 保 GUID）
        string oldFolderPath = "Packages/com.youdoo.victools/Runtime/Shaders/" + shaderName;
        if (System.IO.Directory.Exists(oldFolderPath) && !System.IO.Directory.Exists(folderPath))
            AssetDatabase.MoveAsset(oldFolderPath, folderPath);

        if (!System.IO.Directory.Exists(folderPath))
            System.IO.Directory.CreateDirectory(folderPath);

        string[] files = System.IO.Directory.GetFiles(folderPath, "*.json");
        GenericMenu menu = new GenericMenu();

        if (files.Length == 0)
        {
            menu.AddDisabledItem(new GUIContent("（无预设存档）"));
        }
        else
        {
            foreach (string file in files)
            {
                string fileName = System.IO.Path.GetFileNameWithoutExtension(file);
                string filePath = file;
                Material mat = material;
                menu.AddItem(new GUIContent(fileName), false, () =>
                {
                    EditorApplication.delayCall += () => LoadPresetFile(mat, filePath);
                });
            }
        }
        menu.ShowAsContext();
    }

    private void LoadPresetFile(Material material, string filePath)
    {
        if (material == null || material.shader == null) return;
        if (!System.IO.File.Exists(filePath)) return;

        string json = System.IO.File.ReadAllText(filePath);
        bool hasTexData = json.Contains("\"path\":");

        // 共用三选项对话框（无纹理存档跳过弹框）
        HeaderStyle.LoadTextureChoice choice = hasTexData
            ? HeaderStyle.ShowLoadTextureDialog()
            : new HeaderStyle.LoadTextureChoice(false, false);
        bool loadTextures = hasTexData && choice.LoadTextures;
        bool loadMainTex  = hasTexData && choice.LoadMainTex;

        Undo.RecordObject(material, "加载 Toon 材质预设");

        Shader shader = material.shader;
        int count = ShaderUtil.GetPropertyCount(shader);

        for (int i = 0; i < count; i++)
        {
            string propName = ShaderUtil.GetPropertyName(shader, i);
            var propType = ShaderUtil.GetPropertyType(shader, i);
            if (!material.HasProperty(propName)) continue;

            switch (propType)
            {
                case ShaderUtil.ShaderPropertyType.Color:
                    float[] ca = ExtractFloatArray(json, propName);
                    if (ca != null && ca.Length >= 4)
                        material.SetColor(propName, new Color(ca[0], ca[1], ca[2], ca[3]));
                    break;
                case ShaderUtil.ShaderPropertyType.Vector:
                    float[] va = ExtractFloatArray(json, propName);
                    if (va != null && va.Length >= 4)
                        material.SetVector(propName, new Vector4(va[0], va[1], va[2], va[3]));
                    break;
                case ShaderUtil.ShaderPropertyType.Float:
                case ShaderUtil.ShaderPropertyType.Range:
                    float fv = ExtractFloat(json, propName, float.NaN);
                    if (!float.IsNaN(fv)) material.SetFloat(propName, fv);
                    break;
                case ShaderUtil.ShaderPropertyType.TexEnv:
                    // Tiling/Offset 始终读取
                    float[] tiling = ExtractSubFloatArray(json, propName, "tiling");
                    float[] offset = ExtractSubFloatArray(json, propName, "offset");
                    if (tiling != null && tiling.Length >= 2)
                        material.SetTextureScale(propName, new Vector2(tiling[0], tiling[1]));
                    if (offset != null && offset.Length >= 2)
                        material.SetTextureOffset(propName, new Vector2(offset[0], offset[1]));

                    if (!loadTextures) break;

                    // Toon 专用主纹理：仅非主纹理选项下跳过，保留当前设置。
                    // ToonMainTexturePropertyNames 包含 _BaseMap / _MainTex / _BumpMap。
                    if (ToonMainTexturePropertyNames.Contains(propName) && !loadMainTex) break;

                    string texPath = ExtractTexPath(json, propName);
                    if (!string.IsNullOrEmpty(texPath))
                    {
                        Texture tex = AssetDatabase.LoadAssetAtPath<Texture>(texPath);
                        if (tex != null) material.SetTexture(propName, tex);
                    }
                    break;
            }
        }

        EditorUtility.SetDirty(material);
        // 读档后按属性值同步 keyword，避免"参数改了没反应"
        SyncMaterialKeywords(material);
        Debug.Log($"[CustomToonGUI] 存档已加载：{filePath}");
    }

    private string GetPresetDir(Material material)
    {
        string shaderName = material.shader.name.Replace("/", "_");
        string dir = "Library/VicTools/Toon/" + shaderName;
        if (!System.IO.Directory.Exists(dir))
            System.IO.Directory.CreateDirectory(dir);
        return dir;
    }

    private void SavePreset(Material material)
    {
        string dir = GetPresetDir(material);
        string path = EditorUtility.SaveFilePanel("保存 Toon 材质存档", dir, "ToonPreset", "json");
        if (string.IsNullOrEmpty(path)) return;

        Shader shader = material.shader;
        int count = ShaderUtil.GetPropertyCount(shader);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("{");

        for (int i = 0; i < count; i++)
        {
            string propName = ShaderUtil.GetPropertyName(shader, i);
            var propType = ShaderUtil.GetPropertyType(shader, i);
            if (!material.HasProperty(propName)) continue;

            sb.Append($"  \"{propName}\": ");
            switch (propType)
            {
                case ShaderUtil.ShaderPropertyType.Color:
                    Color c = material.GetColor(propName);
                    sb.Append($"[{c.r}, {c.g}, {c.b}, {c.a}]");
                    break;
                case ShaderUtil.ShaderPropertyType.Vector:
                    Vector4 v = material.GetVector(propName);
                    sb.Append($"[{v.x}, {v.y}, {v.z}, {v.w}]");
                    break;
                case ShaderUtil.ShaderPropertyType.Float:
                case ShaderUtil.ShaderPropertyType.Range:
                    sb.Append(material.GetFloat(propName).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case ShaderUtil.ShaderPropertyType.TexEnv:
                    Texture tex = material.GetTexture(propName);
                    string texPath = tex != null ? AssetDatabase.GetAssetPath(tex).Replace("\\", "/") : "";
                    Vector2 tiling = material.GetTextureScale(propName);
                    Vector2 offset = material.GetTextureOffset(propName);
                    sb.Append($"{{\"path\": \"{texPath}\", \"tiling\": [{tiling.x}, {tiling.y}], \"offset\": [{offset.x}, {offset.y}]}}");
                    break;
                default:
                    sb.Append("null");
                    break;
            }
            if (i < count - 1) sb.AppendLine(",");
            else sb.AppendLine();
        }

        sb.AppendLine("}");
        System.IO.File.WriteAllText(path, sb.ToString());
        Debug.Log($"[CustomToonGUI] 存档已保存：{path}");
    }

    private void LoadPreset(Material material)
    {
        string dir = GetPresetDir(material);
        string path = EditorUtility.OpenFilePanel("加载 Toon 材质存档", dir, "json");
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return;
        LoadPresetFile(material, path);
    }

    // ── JSON 解析工具 ──
    private static float[] ExtractFloatArray(string json, string key)
    {
        string pattern = $"\"{key}\": [";
        int start = json.IndexOf(pattern);
        if (start < 0) return null;
        start += pattern.Length;
        int end = json.IndexOf(']', start);
        if (end < 0) return null;
        string[] parts = json.Substring(start, end - start).Split(',');
        var result = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out result[i])) return null;
        return result;
    }

    private static float ExtractFloat(string json, string key, float fallback)
    {
        string pattern = $"\"{key}\": ";
        int start = json.IndexOf(pattern);
        if (start < 0) return fallback;
        start += pattern.Length;
        int end = start;
        while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '.' || json[end] == '-' || json[end] == 'E' || json[end] == 'e' || json[end] == '+')) end++;
        return float.TryParse(json.Substring(start, end - start), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }

    private static string ExtractTexPath(string json, string key)
    {
        string pattern = $"\"{key}\": {{\"path\": \"";
        int start = json.IndexOf(pattern);
        if (start < 0) return null;
        start += pattern.Length;
        int end = json.IndexOf('"', start);
        return end < 0 ? null : json.Substring(start, end - start);
    }

    private static float[] ExtractSubFloatArray(string json, string key, string subKey)
    {
        string pattern = $"\"{key}\": {{";
        int blockStart = json.IndexOf(pattern);
        if (blockStart < 0) return null;
        int blockEnd = json.IndexOf('}', blockStart);
        if (blockEnd < 0) return null;
        string block = json.Substring(blockStart, blockEnd - blockStart) + "}";
        return ExtractFloatArray(block, subKey);
    }
}

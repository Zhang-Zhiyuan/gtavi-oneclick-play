namespace LarpManager;

public sealed record GraphicsDetail(string Key, string Label, string Section, (string Value, string Label)[] Choices)
{
    static readonly (string, string)[] Quality =
        [("default", "游戏默认"), ("low", "低"), ("medium", "中"), ("high", "高"), ("ultra", "超高")];
    static readonly (string, string)[] Switch =
        [("default", "游戏默认"), ("off", "关闭"), ("on", "开启")];

    public static readonly GraphicsDetail[] Options =
    [
        new("rt_directional_shadows", "太阳光追阴影", "untested", Quality),
        new("rt_local_shadows", "局部光追阴影", "untested", Quality),
        new("bvh_quality", "光追加速结构质量", "untested", Quality),
        new("rt_lod_light_shadows", "远处灯光的光追阴影", "untested", Switch),
        new("rt_dynamic_shadows", "动态物体的光追阴影", "untested", Switch),
        new("global_illumination_quality", "全局光照质量", "untested", Quality),
        new("reflection_quality", "反射质量", "untested", Quality),
        new("volumetrics_quality", "体积效果质量", "untested", Quality),
        new("texture_detail", "纹理细节", "picture",
            [("default", "游戏默认"), ("full", "完整"), ("1 level down", "降低一级"), ("2 levels down", "降低两级")])
    ];
}

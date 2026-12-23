namespace Shoyee.Voice.DeepSeek;

/// <summary>
/// 给模型看的 DeepSeek 语音手册（<c>voice_help</c> 的正文）。
///
/// DeepSeek TTS 只认音色 id，没有风格标签、音频标签与音色设计：
/// 这些是 MiMo 的方言，写在这里是为了让模型知道「当前这家不支持」，不要照搬。
/// </summary>
internal static class DeepSeekVoiceGuide
{
    /// <summary>手册正文。</summary>
    public const string Text = """
        DeepSeek 语音合成（/v1/tools/tts）用法

        voice_speak 参数：
        - text：要合成的文本（必填）
        - style：**当前供应商不支持**，会被忽略；不要靠它控制语气
        - voice：音色 id，可选 stella / tide；不传用配置里的默认音色

        音色：
        - stella（海星，女声，默认）
        - tide（暗潮，男声）

        写法：
        - 只支持纯正文；没有 (风格) 标签、[叹气] 音频标签、音色设计提示词。
        - 语种由文本自动识别：普通话、粤语、英语、日语、韩语、马来语、阿拉伯语、印尼语、泰语、越南语。
        - 不能调节语速；单次最多 10,000 个计费字符（汉字算 2 个），实际工具层另有限制，长文请分段。
        - 合成前默认会去掉 Markdown 标记；正文里的 *、#、[链接](…) 不会念出来。

        注意事项：
        - 想表达情绪，只能靠文本本身的措辞与标点，不要写标签。
        - 英文缩写、专有名词按原样发音即可，不要为了发音改成拼音。
        """;
}

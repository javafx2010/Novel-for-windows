using Novel.Models;

namespace Novel.Services
{
    /// <summary>
    /// edge-tts 音色目录：旁白固定「晓伊」，角色音色按人物确定性分配（同人永远同声），
    /// 可在人物设计对话框中手动指定覆盖。
    /// </summary>
    public static class VoiceCatalog
    {
        /// <summary>旁白音色：zh-CN-XiaoyiNeural「晓伊」。</summary>
        public const string NarratorVoice = "zh-CN-XiaoyiNeural";

        public sealed record VoiceOption(string Id, string Label);

        /// <summary>角色可用音色池（不含旁白「晓伊」，避免与旁白撞声）。</summary>
        public static readonly VoiceOption[] CharacterVoices =
        {
            new("zh-CN-XiaoxiaoNeural", "晓晓 · 女声"),
            new("zh-CN-YunxiNeural", "云希 · 男声"),
            new("zh-CN-YunjianNeural", "云健 · 男声"),
            new("zh-CN-YunyangNeural", "云扬 · 男声"),
            new("zh-CN-YunxiaNeural", "云夏 · 少年声"),
        };

        /// <summary>解析人物音色：显式指定优先，否则按 Id 确定性分配（跨启动一致）。</summary>
        public static string ResolveVoice(Character? character)
        {
            if (character is not null)
            {
                var explicitVoice = (character.Voice ?? "").Trim();
                if (explicitVoice.Length > 0 && CharacterVoices.Any(v => v.Id == explicitVoice))
                {
                    return explicitVoice;
                }
                var hash = 0;
                foreach (var b in character.Id.ToByteArray())
                {
                    hash = (hash * 31 + b) & 0x7fffffff;
                }
                return CharacterVoices[hash % CharacterVoices.Length].Id;
            }
            return NarratorVoice;
        }

        /// <summary>音色 id → 展示名（未知 id 原样返回）。</summary>
        public static string LabelOf(string voiceId)
        {
            if (voiceId == NarratorVoice) return "晓伊 · 旁白";
            return CharacterVoices.FirstOrDefault(v => v.Id == voiceId)?.Label ?? voiceId;
        }
    }
}

using Novel.Models;

namespace Novel.Services
{
    /// <summary>首次启动时的示例书稿（对应交互原型《星海拾遗》）。</summary>
    public static class SampleData
    {
        public static NovelProject Create()
        {
            var c1 = new Chapter
            {
                Title = "第一章 陨星之夜",
                Status = ChapterStatus.Done,
                Pov = "林深",
                Tags = "开篇,伏笔",
                Summary = "陨星坠落旧城，林深在钟楼下目击全程，收音机里出现神秘计数声。",
                Rtf = RtfText.FromParagraphs(
                    "陨星坠落的那天，林深正在旧城的钟楼下修一台老式收音机。",
                    "零件的金属气味混着雨后潮湿的尘灰，钻进他的袖口。旋钮转动时发出细碎的咔哒声，像某种远古生物的最后喘息。他一直觉得，这台机器里住着一个不肯说话的人。",
                    "然后，天空亮了。",
                    "不是闪电那种惨白，而是一种近乎温柔的、缓慢铺开的橙红。他抬起头，看见一道火光划过铅灰色的云层，拖着长长的尾巴，朝着城外的荒原坠去。钟楼的指针停在十一点四十七分，此后整整三天，旧城的时间都没有再动过。",
                    "收音机里忽然传出一段陌生的频率。没有杂音，只有极轻的、像是有人在黑暗中数数的声音：“……七，八，九。”",
                    "林深握紧了螺丝刀。他后来无数次想起这一刻，却始终无法解释自己为什么没有立刻离开。也许是因为那个声音太像母亲的语气，也许是因为他早就厌倦了这座城里所有正确的答案。"),
            };
            var c2 = new Chapter
            {
                Title = "第二章 无声的信号",
                Status = ChapterStatus.Done,
                Pov = "苏晚",
                Tags = "双线",
                Summary = "苏晚在观测站记录到引力异常，决定违规保存原始数据。",
                Rtf = RtfText.FromParagraphs(
                    "苏晚在三百公里外看见了同一道火光。",
                    "她站在观测站的穹顶下，手里端着一杯早已凉透的茶。仪器屏幕上，那条代表引力扰动的曲线像被谁用力按了一下，随后归于平静，安静得令人不安。",
                    "“不是陨石。”她对着空无一人的值班室说。陨石不会让时间打一个趔趄。",
                    "按照规程，异常数据应在三十分钟内上报并清洗。苏晚看着倒计时跳到最后一秒，伸手拔掉了存储阵列的电源。这是她十年来第一次违规，心跳却平稳得出奇——仿佛她等这一天已经等了很久。"),
            };
            var c3 = new Chapter
            {
                Title = "第三章 旧城来信",
                Status = ChapterStatus.Writing,
                Pov = "林深",
                Tags = "回忆,悬念",
                Summary = "林深收到母亲十年前寄出的信，邮戳却在坠星之后。",
                Notes = "结尾需要补一段环境描写。",
                Rtf = RtfText.FromParagraphs(
                    "信是在废品站的旧邮筒里找到的。",
                    "牛皮纸信封被雨水泡得发胀，字迹却依然清晰。林母的字一向瘦而直，像她钉在门框上的那排木条。落款日期是十年前，邮戳却是三天前——坠星之后的第三天。",
                    "信只有一句话：“拾荒者会来敲门，别修那台收音机。”",
                    "林深把信读了十七遍。他数过，一遍不多，一遍不少。然后他把信折好放回口袋，拎起工具箱，朝着钟楼走去。有些话的作用不是让人听从，而是让人偏偏要去做。"),
            };
            var c4 = new Chapter
            {
                Title = "第四章 档案的裂缝",
                Status = ChapterStatus.Draft,
                Pov = "顾砚",
                Tags = "新角色",
                Summary = "顾砚调阅档案，发现旧城七十年来共十一次时间停摆记录。",
                Rtf = RtfText.FromParagraphs(
                    "（草稿）档案室在地下三层，恒温十八度。顾砚的钥匙能打开九百个抽屉，但今夜他只关心一个编号：JC-1147。"),
            };
            var c5 = new Chapter
            {
                Title = "第五章 荒原拾荒人",
                Status = ChapterStatus.Draft,
                Pov = "林深",
                Summary = "拾遗者组织首次登场，林深被迫交出收音机。",
                Rtf = RtfText.FromParagraphs("（草稿）荒原上的雾是从地底升起来的，带着铁锈味。"),
            };
            var c6 = new Chapter
            {
                Title = "第六章 观测站的叛徒",
                Status = ChapterStatus.Draft,
                Pov = "苏晚",
                Summary = "苏晚发现站内有人一直在向联邦总部发送加密数据。",
                Rtf = RtfText.FromParagraphs("（草稿）加密信道的频率，和收音机里那个数数的声音，是同一个波段。"),
            };
            var c7 = new Chapter { Title = "第七章 未命名", Status = ChapterStatus.Draft, Rtf = "" };
            var c8 = new Chapter { Title = "第八章 未命名", Status = ChapterStatus.Draft, Rtf = "" };

            var lin = new Character
            {
                Name = "林深", Role = "主角 · 钟楼修理师", Color = "#5B5BD6", X = 380, Y = 130, Avatar = "mech",
                Description = "沉默寡言，对机械的声音有近乎执念的敏感。母亲十年前失踪，是全书悬念的线头。",
                Tags = "固执,听觉敏锐",
                ChapterIds = { c1.Id, c3.Id, c5.Id },
            };
            var su = new Character
            {
                Name = "苏晚", Role = "领航员 · 联邦观测站", Color = "#2E9E6B", X = 600, Y = 255, Avatar = "science",
                Description = "理性克制，第一个发现“引力被按了一下”的人。与林深因一封错寄的信产生交集。",
                Tags = "严谨,失眠症",
                ChapterIds = { c2.Id, c6.Id },
            };
            var gu = new Character
            {
                Name = "顾砚", Role = "对手 · 联邦档案管理员", Color = "#D98A2B", X = 395, Y = 385, Avatar = "detective",
                Description = "掌握旧城七十年档案的钥匙，动机成谜。他知道每一次“时间停摆”的真相。",
                Tags = "神秘,档案控",
                ChapterIds = { c4.Id },
            };
            var zhou = new Character
            {
                Name = "老周", Role = "导师 · 废品站站长", Color = "#5A6B7D", X = 150, Y = 260, Avatar = "oldman",
                Description = "林深的忘年交，嘴上刻薄心里柔软，收藏着一段谁也修不好的旧收音机。",
                Tags = "毒舌,守望者",
                ChapterIds = { c1.Id, c3.Id, c5.Id },
            };
            var mu = new Character
            {
                Name = "林母", Role = "失踪的母亲", Color = "#B8578F", X = 165, Y = 95, Avatar = "woman1",
                Description = "十年前消失于旧城。坠星之后，一封邮戳错位的信寄到了林深手中。",
                Tags = "悬念",
                ChapterIds = { c1.Id, c3.Id },
            };
            var dog = new Character
            {
                Name = "阿黄", Role = "宠物 · 老周的土狗", Color = "#C98A3C", X = 250, Y = 150, Avatar = "dog",
                Description = "老周废品站的看门土狗，唯一能听懂收音机计数声的生物，常在关键时刻出现在荒原。",
                Tags = "宠物,通灵",
                ChapterIds = { c1.Id, c5.Id },
            };

            var v1 = new Volume { Title = "第一卷 余烬", Chapters = { c1, c2, c3, c4 } };
            var v2 = new Volume { Title = "第二卷 潮汐", Chapters = { c5, c6, c7 } };
            var v3 = new Volume { Title = "第三卷 归航", Chapters = { c8 } };

            var e1 = new TimelineEvent
            {
                Title = "陨星坠向荒原", Date = "星历 2147.03.12 · 深夜", Color = "#5B5BD6", EType = "导火索",
                Text = "陨星坠落在旧城西侧荒原，全城钟表停摆，林深的收音机里出现计数声。",
                VolumeId = null, ChapterIds = { c1.Id }, CharacterIds = { lin.Id },
            };

            var clockScene = new Scene
            {
                Name = "钟楼下的修理铺", SType = "内景", Emoji = "🕰", Color = "#5B5BD6",
                Description = "林深的修理铺，塞满待修的老机器；墙上的挂钟永远停在十一点四十七分。",
                Time = "黄昏", Weather = "雨后", Light = "暖黄台灯", Mood = "沉静", Tags = "主场景,回忆",
                BgmId = "embers", BgmVolume = 0.5, BgmLoop = true,
                ChapterIds = { c1.Id, c3.Id }, CharIds = { lin.Id, zhou.Id, dog.Id },
            };
            var wastelandScene = new Scene
            {
                Name = "坠星荒原", SType = "外景", Emoji = "✦", Color = "#2E9E6B",
                Description = "城西的荒原，陨星坠落处留下一个边缘光滑的浅坑，夜里会发出微弱的嗡鸣。",
                Time = "深夜", Weather = "薄雾", Light = "星陨橙红", Mood = "不安", Tags = "关键地点",
                BgmId = "fog", BgmVolume = 0.6, BgmLoop = true,
                ChapterIds = { c1.Id, c5.Id }, CharIds = { lin.Id },
            };
            var stationScene = new Scene
            {
                Name = "联邦观测站穹顶", SType = "内景", Emoji = "🔭", Color = "#D98A2B",
                Description = "三百公里外的观测站值班室，苏晚的茶总是凉透——她是唯一不睡觉的人。",
                Time = "同夜", Weather = "晴", Light = "冷白荧光", Mood = "克制", Tags = "双线",
                BgmId = "tide", BgmVolume = 0.45, BgmLoop = true,
                ChapterIds = { c2.Id, c6.Id }, CharIds = { su.Id },
            };
            var archiveScene = new Scene
            {
                Name = "地下三层档案室", SType = "内景", Emoji = "🗄", Color = "#5A6B7D",
                Description = "恒温十八度的档案库，九百个抽屉里锁着旧城七十年的秘密。",
                Time = "午后", Weather = "—", Light = "惨白顶灯", Mood = "压抑", Tags = "线索",
                BgmId = "clock", BgmVolume = 0.5, BgmLoop = true,
                ChapterIds = { c4.Id }, CharIds = { gu.Id },
            };

            c1.Track = new ChapterTrack
            {
                Lanes =
                {
                    new TrackLane
                    {
                        Name = "旁白", Color = "#5A6B7D",
                        Clips =
                        {
                            new TrackClip { Start = 1, Dur = 5, Type = "旁白", Label = "旁白", Text = "陨星坠落的那天，林深正在旧城的钟楼下修一台老式收音机。" },
                        },
                    },
                    new TrackLane
                    {
                        CharId = lin.Id, Name = lin.Name, Color = lin.Color,
                        Clips =
                        {
                            new TrackClip { Start = 8, Dur = 4, Type = "对话", Label = "对话", Text = "这台机器里住着一个不肯说话的人。" },
                            new TrackClip { Start = 20, Dur = 3, Type = "对话", Label = "对话", Text = "然后，天空亮了。" },
                        },
                    },
                    new TrackLane
                    {
                        CharId = dog.Id, Name = dog.Name, Color = dog.Color,
                        Clips =
                        {
                            new TrackClip { Start = 25, Dur = 3, Type = "出场", Label = "出场", Text = "阿黄在雾里突然停下，朝着荒原竖起耳朵。" },
                        },
                    },
                },
                Events =
                {
                    new TrackMark { RefId = e1.Id, Start = 12, Dur = 5 },
                },
                Scenes =
                {
                    new TrackMark { RefId = clockScene.Id, Start = 0, Dur = 10 },
                    new TrackMark { RefId = wastelandScene.Id, Start = 10, Dur = 10 },
                },
            };
            c2.Track = new ChapterTrack
            {
                Lanes =
                {
                    new TrackLane
                    {
                        Name = "旁白", Color = "#5A6B7D",
                        Clips = { new TrackClip { Start = 1, Dur = 5, Type = "旁白", Label = "旁白", Text = "苏晚在三百公里外看见了同一道火光。" } },
                    },
                    new TrackLane
                    {
                        CharId = su.Id, Name = su.Name, Color = su.Color,
                        Clips = { new TrackClip { Start = 8, Dur = 4, Type = "对话", Label = "对话", Text = "不是陨石。" } },
                    },
                },
                Scenes = { new TrackMark { RefId = stationScene.Id, Start = 0, Dur = 10 } },
            };

            var project = new NovelProject
            {
                Title = "星海拾遗",
                Author = "",
                Synopsis = "每七十一年一次的星陨夜，旧城的时间停摆了。修理师林深、观测员苏晚与档案官顾砚，被同一道火光卷入七十年的谜团。",
                Volumes = { v1, v2, v3 },
                Characters = { lin, su, gu, zhou, mu, dog },
                Relationships =
                {
                    new Relationship { FromId = lin.Id, ToId = mu.Id,   Name = "母子",       Type = "亲属", Color = "#B8578F", Description = "母亲十年前失踪；坠星后一封邮戳错位的信寄到林深手中，是全书最大悬念。" },
                    new Relationship { FromId = lin.Id, ToId = su.Id,   Name = "盟友",       Type = "友情", Color = "#2E9E6B", Description = "因一封错寄的信产生交集，观测站线与旧城线在此汇合。" },
                    new Relationship { FromId = lin.Id, ToId = zhou.Id, Name = "师徒",       Type = "师徒", Color = "#D98A2B", Description = "老周教林深修机器，也替他母亲守着一个不肯说出口的秘密。" },
                    new Relationship { FromId = zhou.Id, ToId = mu.Id, Name = "旧识 · 秘密", Type = "其他", Color = "#8FA0B3", Description = "废品站里那台修不好的收音机，正是林母留下的。" },
                    new Relationship { FromId = su.Id,  ToId = gu.Id,   Name = "对手",       Type = "敌对", Color = "#E5484D", Description = "顾砚怀疑苏晚私藏观测数据，两人在档案与数据间反复博弈。" },
                    new Relationship { FromId = gu.Id,  ToId = mu.Id,   Name = "知情者",     Type = "其他", Color = "#5A6B7D", Description = "地下档案 JC-1147 中，记录着林母失踪当夜的真相。" },
                },
                WorldTerms =
                {
                    new WorldTerm { Term = "旧城",       Description = "联邦边缘的老工业区，钟楼停摆后全城陷入“无时间”状态，居民以收音机的杂音报时。" },
                    new WorldTerm { Term = "拾遗者",     Description = "坠星事件后出现的神秘群体，收集散落的“星骸碎片”，碎片能让人听见过去的声音。" },
                    new WorldTerm { Term = "星陨",       Description = "每七十一年一次的天象，伴随局部时间停摆。档案显示旧城已记录十一次。" },
                    new WorldTerm { Term = "联邦观测站", Description = "位于荒原以北三百公里，负责监测引力异常，实际掌握着被封锁的真相。" },
                },
                Notes =
                {
                    new Note { Text = "灵光：老周的收音机就是第一台“听见过去”的机器，可以在第三章埋伏笔。", CreatedAt = new DateTime(2026, 11, 27, 23, 12, 0) },
                    new Note { Text = "苏晚的失眠症可以和“时间停摆”呼应——她是唯一没有睡着的人。", CreatedAt = new DateTime(2026, 11, 26, 21, 40, 0) },
                    new Note { Text = "待查：钟楼指针停摆时刻 11:47，是否要与第十一章的倒计时呼应？", CreatedAt = new DateTime(2026, 11, 26, 9, 5, 0) },
                },
                Scenes = { clockScene, wastelandScene, stationScene, archiveScene },
                TimelineEvents =
                {
                    e1,
                    new TimelineEvent
                    {
                        Title = "引力异常记录", Date = "星历 2147.03.12 · 同夜", Color = "#2E9E6B", EType = "转折点",
                        Text = "苏晚在观测站记录到引力扰动，曲线随后彻底归于平静；她违规保存了原始数据。",
                        VolumeId = null, ChapterIds = { c2.Id }, CharacterIds = { su.Id },
                    },
                    new TimelineEvent
                    {
                        Title = "错位的来信", Date = "星历 2147.03.15", Color = "#D98A2B", EType = "伏笔",
                        Text = "林深在废品站旧邮筒发现母亲十年前寄出的信，邮戳日期却在坠星之后。",
                        VolumeId = null, ChapterIds = { c3.Id }, CharacterIds = { lin.Id, mu.Id, zhou.Id },
                    },
                    new TimelineEvent
                    {
                        Title = "档案 JC-1147", Date = "星历 2147.03.18", Color = "#5A6B7D", EType = "日常铺垫",
                        Text = "顾砚调阅联邦档案，发现旧城七十年来共十一次“时间停摆”记录，其中一页被人撕去。",
                        VolumeId = null, ChapterIds = { c4.Id }, CharacterIds = { gu.Id, mu.Id },
                    },
                },
                DailyGoal = 2000,
                TodayBase = 1240,
                TodayDate = DateTime.Now.ToString("yyyy-MM-dd"),
            };
            TrackLayoutService.ApplySpeechDurations(project);
            return project;
        }
    }
}

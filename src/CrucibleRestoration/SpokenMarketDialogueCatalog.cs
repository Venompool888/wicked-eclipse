using System;
using System.Collections.Generic;

namespace CrucibleRestoration
{
    /// <summary>
    /// Localized subtitle payload matching Il2CppMoon.Forsaken.LocalizedMessage language properties.
    /// Missing locales remain empty strings so the game's native FallbackToEnglish handles them.
    /// </summary>
    public sealed class SpokenMarketTexts
    {
        public string English { get; init; } = string.Empty;
        public string French { get; init; } = string.Empty;
        public string Italian { get; init; } = string.Empty;
        public string German { get; init; } = string.Empty;
        public string Spanish { get; init; } = string.Empty;
        public string BrazilianPortuguese { get; init; } = string.Empty;
        public string TraditionalChinese { get; init; } = string.Empty;
        public string SimplifiedChinese { get; init; } = string.Empty;
        public string Korean { get; init; } = string.Empty;
        public string Russian { get; init; } = string.Empty;
        public string Japanese { get; init; } = string.Empty;
        public string Polish { get; init; } = string.Empty;
        public string Turkish { get; init; } = string.Empty;

        public int PopulatedLocaleCount
        {
            get
            {
                int count = 0;
                if (!string.IsNullOrEmpty(English)) count++;
                if (!string.IsNullOrEmpty(French)) count++;
                if (!string.IsNullOrEmpty(Italian)) count++;
                if (!string.IsNullOrEmpty(German)) count++;
                if (!string.IsNullOrEmpty(Spanish)) count++;
                if (!string.IsNullOrEmpty(BrazilianPortuguese)) count++;
                if (!string.IsNullOrEmpty(TraditionalChinese)) count++;
                if (!string.IsNullOrEmpty(SimplifiedChinese)) count++;
                if (!string.IsNullOrEmpty(Korean)) count++;
                if (!string.IsNullOrEmpty(Russian)) count++;
                if (!string.IsNullOrEmpty(Japanese)) count++;
                if (!string.IsNullOrEmpty(Polish)) count++;
                if (!string.IsNullOrEmpty(Turkish)) count++;
                return count;
            }
        }
    }

    /// <summary>
    /// Presentation restoration spec for one of Elsa's 7 Sacrament marketplace TimelineActionView lines (#52).
    /// Never mutates Quantum simulation or ActionData GUIDs; all referenced audio resides in native Voice.pck.
    /// </summary>
    public sealed class SpokenMarketLine
    {
        public long ActionGuid { get; init; }
        public string LineName { get; init; } = string.Empty;
        public string MessageId { get; init; } = string.Empty;
        public string SourceMessageId { get; init; } = string.Empty;
        public string SourceBuild { get; init; } = string.Empty;
        public int SlotDurationMs { get; init; }
        public int AudioDurationMs { get; init; }
        public string AudioEventGuid { get; init; }
        public uint ExpectedWwiseEventId { get; init; }
        public SpokenMarketTexts Texts { get; init; } = new SpokenMarketTexts();

        public bool UsesNativeAudio => string.IsNullOrEmpty(AudioEventGuid);
        public bool HasAudioFallback => !UsesNativeAudio;

        public bool TryGetAudioGuidParts(out ulong data1, out ulong data2)
        {
            if (UsesNativeAudio)
            {
                data1 = 0UL;
                data2 = 0UL;
                return false;
            }

            (data1, data2) = SpokenMarketDialogueCatalog.ToSerializableGuidParts(Guid.Parse(AudioEventGuid));
            return true;
        }
    }

    /// <summary>
    /// Tracks original SubtitleAnimator text assets before first runtime override so
    /// repeated dialogue plays stay idempotent and session exit / quit restores cleanly.
    /// </summary>
    public sealed class SpokenMarketRestoreTracker<TSubtitle, TMessage, TTimeline>
        where TSubtitle : class
        where TMessage : class
        where TTimeline : class
    {
        public readonly record struct TrackedEntry(
            TSubtitle Subtitle,
            TMessage OriginalMessage,
            TTimeline Timeline,
            TMessage InstalledMessage = null);

        private readonly Dictionary<IntPtr, TrackedEntry> _entries = new Dictionary<IntPtr, TrackedEntry>();

        public int Count => _entries.Count;

        public bool Track(
            IntPtr subtitleKey,
            TSubtitle subtitle,
            TMessage currentMessage,
            TTimeline timeline,
            Func<TSubtitle, bool> isSubtitleAlive,
            Func<TMessage, bool> isRuntimeMessage,
            TMessage installedMessage = null)
        {
            if (subtitleKey == IntPtr.Zero || subtitle == null || isSubtitleAlive == null || isRuntimeMessage == null)
                return false;

            if (_entries.TryGetValue(subtitleKey, out var existing) && isSubtitleAlive(existing.Subtitle))
            {
                bool reusedWithNewNative = currentMessage != null && !isRuntimeMessage(currentMessage) &&
                    !ReferenceEquals(currentMessage, existing.OriginalMessage);
                TMessage nextOriginal = reusedWithNewNative ? currentMessage : existing.OriginalMessage;
                TTimeline nextTimeline = reusedWithNewNative ? timeline : (existing.Timeline ?? timeline);
                TMessage nextInstalled = installedMessage ?? existing.InstalledMessage;
                if (reusedWithNewNative ||
                    !ReferenceEquals(nextTimeline, existing.Timeline) ||
                    !ReferenceEquals(nextInstalled, existing.InstalledMessage))
                {
                    _entries[subtitleKey] = existing with
                    {
                        OriginalMessage = nextOriginal,
                        Timeline = nextTimeline,
                        InstalledMessage = nextInstalled
                    };
                }
                return reusedWithNewNative;
            }

            if (currentMessage != null && isRuntimeMessage(currentMessage))
                return false;

            _entries[subtitleKey] = new TrackedEntry(subtitle, currentMessage, timeline, installedMessage);
            return true;
        }

        public static bool ShouldRestore(
            in TrackedEntry entry,
            TMessage currentMessage,
            Func<TMessage, TMessage, bool> matchesInstalled)
        {
            if (entry.InstalledMessage == null || currentMessage == null || matchesInstalled == null)
                return false;
            return matchesInstalled(currentMessage, entry.InstalledMessage);
        }

        public TrackedEntry[] DrainAll()
        {
            if (_entries.Count == 0) return Array.Empty<TrackedEntry>();
            var snapshot = new TrackedEntry[_entries.Count];
            _entries.Values.CopyTo(snapshot, 0);
            _entries.Clear();
            return snapshot;
        }

        public void Clear() => _entries.Clear();
    }

    /// <summary>
    /// Pure catalog for Elsa's 7 Sacrament marketplace lines (#52):
    /// - 3 verbatim native-audio lines (EndGame_Line4, Retalk_Line2, Retalk_Line3): restore official
    ///   multi-locale text while letting OpenBeta's intact Voice.pck events play untouched.
    /// - 4 stripped OpenBeta slots (EndGame_Line1..3, Retalk_Line1): restore official 22928553/OpenBeta
    ///   multi-locale text and bind LocalizedMessage.AudioEvent to Elsa's resident Voice.pck events.
    /// Zero embedded audio bytes; zero game file edits.
    /// </summary>
    public static class SpokenMarketDialogueCatalog
    {
        public const long EndGameLine1 = 571957780569543928L;
        public const long EndGameLine2 = 2028580767490026870L;
        public const long EndGameLine3 = 4012702453674687684L;
        public const long EndGameLine4 = 1281427994422451237L;
        public const long RetalkLine1 = 3103640412360626543L;
        public const long RetalkLine2 = 1407000977558877106L;
        public const long RetalkLine3 = 4015608539523114218L;

        private static readonly SpokenMarketLine _endGameLine1 = new SpokenMarketLine
        {
            ActionGuid = EndGameLine1,
            LineName = "npcElsaSacramentMarketplaceEndGame_Line1",
            MessageId = "CrucibleRestoration.SpokenMarket.EndGame_Line1",
            SourceMessageId = "NPCs.quests.spokenAndUnspoken.elsaAtWhisper.afterInquisition.retalkLine1",
            SourceBuild = "27544212",
            SlotDurationMs = 5167,
            AudioDurationMs = 2875,
            AudioEventGuid = "C988BE97-00B7-4C6B-BF5F-E4C2088BC740",
            ExpectedWwiseEventId = 3167023188u,
            Texts = new SpokenMarketTexts
            {
                English = "This city was built atop the graves of the ancients. ",
                French = "Cette ville a été construite sur les tombes des anciens. ",
                Italian = "Questa città è stata costruita sulle tombe degli antichi. ",
                German = "Diese Stadt ist auf den Gräbern der Altvorderen errichtet. ",
                Spanish = "Esta ciudad se construyó sobre las tumbas de los ancestros. ",
                BrazilianPortuguese = "Essa cidade foi construída sobre túmulos ancestrais. ",
                TraditionalChinese = "這座城市是建立在先祖的墳墓之上。 ",
                SimplifiedChinese = "这座城市正是建于古人的坟墓之上。 ",
                Korean = "이 도시는 고대인의 무덤 위에 세워졌어. ",
                Russian = "Этот город возвели поверх могил древних. ",
                Japanese = "この街は、古代の墓の上に築かれたのね。 ",
                Polish = "To miasto zostało wzniesione na grobach starożytnych. ",
                Turkish = "Bu şehir, kadimlerin mezarlarının üzerine kuruldu. ",
            },
        };

        private static readonly SpokenMarketLine _endGameLine2 = new SpokenMarketLine
        {
            ActionGuid = EndGameLine2,
            LineName = "npcElsaSacramentMarketplaceEndGame_Line2",
            MessageId = "CrucibleRestoration.SpokenMarket.EndGame_Line2",
            SourceMessageId = "NPCs.quests.spokenAndUnspoken.elsaAtWhisper.afterInquisition.interact1Line4",
            SourceBuild = "27544212",
            SlotDurationMs = 7350,
            AudioDurationMs = 5867,
            AudioEventGuid = "C86DBA9B-FA97-414E-BC82-6CCE90B73501",
            ExpectedWwiseEventId = 2239352428u,
            Texts = new SpokenMarketTexts
            {
                English = "Sorry, I never introduced myself. I am Elsa, a historian.",
                French = "Pardonnez-moi, je ne me suis pas présentée. Je m'appelle Elsa, je suis historienne.",
                Italian = "Scusate, non mi sono presentata. Sono Elsa, una storica.",
                German = "Ich habe mich nicht vorgestellt. Ich bin Elsa, eine Historikerin.",
                Spanish = "Perdona, no me he presentado. Me llamo Elsa y soy historiadora.",
                BrazilianPortuguese = "Perdão, não cheguei a me apresentar. Meu nome é Elsa. Sou historiadora.",
                TraditionalChinese = "抱歉，我尚未自我介紹。我叫艾爾莎，是一名歷史學家。",
                SimplifiedChinese = "真是失礼，我还没有介绍我自己。我是艾尔莎，是个历史学家。",
                Korean = "미안, 내 소개를 안 했네. 난 역사학자 엘사야.",
                Russian = "Да, я совсем забыла представиться. Я Эльза, историк.",
                Japanese = "ごめんなさい、自己紹介してなかったわ。私はエルサ、歴史家よ。",
                Polish = "Wybacz, nie przedstawiłam się. Jestem Elsa, historyczka.",
                Turkish = "Kusura bakma, kendimi tanıtmadım. Ben Elsa, tarihçiyim.",
            },
        };

        private static readonly SpokenMarketLine _endGameLine3 = new SpokenMarketLine
        {
            ActionGuid = EndGameLine3,
            LineName = "npcElsaSacramentMarketplaceEndGame_Line3",
            MessageId = "CrucibleRestoration.SpokenMarket.EndGame_Line3",
            SourceMessageId = "NPCs.quests.spokenAndUnspoken.elsaAtWhisper.afterInquisition.interact1Line5",
            SourceBuild = "22928553",
            SlotDurationMs = 6617,
            AudioDurationMs = 6024,
            AudioEventGuid = "26147C31-2F6A-4C4E-B758-3B76A1CC2C69",
            ExpectedWwiseEventId = 3961206956u,
            Texts = new SpokenMarketTexts
            {
                English = "There are relics of your kind all over Sacra. Another was just discovered in the stone mason’s shop, by the cemetery.",
                French = "On trouve de nombreux vestiges de votre peuple sur Sacra. Une nouvelle ruine vient d'être découverte dans l'échoppe du tailleur de pierres, vers le cimetière.",
                Italian = "Ci sono reliquie del vostro popolo sparse per tutta Sacra. Ne hanno appena scoperta una alla bottega dello scalpellino, vicino al cimitero.",
                German = "Die Relikte Eurer Art ruhen in ganz Sacra. Gerade wurde eines in der Werkstatt des Steinmetz am Friedhof entdeckt.",
                Spanish = "Hay reliquias de tu gente por toda la isla de Sacra. Acaban de descubrir otra en el taller del cantero, cerca del cementerio.",
                BrazilianPortuguese = "Há relíquias do seu povo por toda Sacra. Acabamos de descobrir outra na lapidaria perto do cemitério.",
                TraditionalChinese = "<%g 你 | 妳 %>族人的遺跡遍布聖禮。有另外一處才剛在石匠的店裡發現，就在墓園旁。",
                SimplifiedChinese = "<%g 你们 | 妳们 %>一族的遗迹遍布整个圣地。墓地旁的石匠铺里就刚刚发现一座。",
                Korean = "새크라에는 너희 종족의 유산이 널려 있어. 얼마 전에 또 하나가 발견됐는데, 묘지 근처에 있는 어느 석공의 가게 밑이야.",
                Russian = "Реликвии твоего народа сохранились по всей Сакре. Совсем недавно очередную обнаружили в мастерской каменщика, недалеко от кладбища.",
                Japanese = "あなたの一族が残した遺物がサクラ島の至る所で見つかってる。つい最近も、墓地の近くにある石工の工房で遺物が発見されたわ。",
                Polish = "Na całej Sakrze można znaleźć relikty pozostawione przez twych pobratymców. Kolejny z nich odkryto właśnie w zakładzie kamieniarskim przy cmentarzu.",
                Turkish = "",
            },
        };

        private static readonly SpokenMarketLine _endGameLine4 = new SpokenMarketLine
        {
            ActionGuid = EndGameLine4,
            LineName = "npcElsaSacramentMarketplaceEndGame_Line4",
            MessageId = "CrucibleRestoration.SpokenMarket.EndGame_Line4",
            SourceMessageId = "NPCs.quests.spokenAndUnspoken.elsaAtWhisper.afterInquisition.interact1Line6",
            SourceBuild = "22928553",
            SlotDurationMs = 8400,
            AudioDurationMs = 7972,
            AudioEventGuid = null,
            ExpectedWwiseEventId = 3682985441u,
            Texts = new SpokenMarketTexts
            {
                English = "You should see it for yourself! Perhaps it’s your temple, your library. Your tomb?",
                French = "Vous devriez aller voir\u00A0! Il s'agit peut-être d'un temple, d'une bibliothèque ou d'un tombeau Cérime...",
                Italian = "Dovreste vederla coi vostri occhi! Potrebbe essere un tempio, una biblioteca... O forse una tomba?",
                German = "Das solltet Ihr Euch ansehen! Vielleicht war es Euer Tempel, Eure Bibliothek\u00A0– Euer Grab?",
                Spanish = "¡Deberías verla con tus propios ojos! Puede que sea tu templo, tu biblioteca... o tu cripta.",
                BrazilianPortuguese = "Deveria ver com seus próprios olhos! Talvez seja seu templo, sua biblioteca... seu túmulo?",
                TraditionalChinese = "<%g 你 | 妳 %>應該親眼看看！或許那會是<%g 你們 | 妳們 %>的神廟，或<%g 你們 | 妳們 %>的圖書館。還是<%g 你們 | 妳們 %>的墳墓？",
                SimplifiedChinese = "去亲眼看看吧！也许那里恰好是<%g 你们 | 妳们 %>的神殿、图书馆。或者，是<%g 你们 | 妳们 %>的坟墓？",
                Korean = "너도 가서 직접 봐야 해! 어쩌면 너희 사원이나 도서관일 수도 있잖아. 무덤일 수도 있고!",
                Russian = "Непременно сходи <%g сам | сама %> посмотреть! Вдруг это ваш храм или ваша библиотека. Ваша могила?..",
                Japanese = "自分の目で確かめてみて！ セリムの神殿か図書館、もしくは墓かもしれない。",
                Polish = "Musisz go zobaczyć! Może to wasza świątynia albo biblioteka. A może grobowiec?",
                Turkish = "",
            },
        };

        private static readonly SpokenMarketLine _retalkLine1 = new SpokenMarketLine
        {
            ActionGuid = RetalkLine1,
            LineName = "npcElsaSacramentMarketplaceRetalk_Line1",
            MessageId = "CrucibleRestoration.SpokenMarket.Retalk_Line1",
            SourceMessageId = "NPCs.quests.spokenAndUnspoken.elsaAtWhisper.afterInquisition.retalkLine2",
            SourceBuild = "22928553",
            SlotDurationMs = 5150,
            AudioDurationMs = 3141,
            AudioEventGuid = "956BAC85-AA37-40B4-9E77-37F1620A12BB",
            ExpectedWwiseEventId = 568164079u,
            Texts = new SpokenMarketTexts
            {
                English = "Come find me in the mason’s shop and I’ll show you just what I mean.",
                French = "Venez me voir à l'échoppe du tailleur. Je vous montrerai.",
                Italian = "Fatemi visita alla bottega dello scalpellino e vi mostrerò cosa intendo.",
                German = "Sucht mich in der Steinmetzwerkstatt auf und ich zeige Euch, was ich meine.",
                Spanish = "Ven a verme al taller del cantero y te mostraré a qué me refiero.",
                BrazilianPortuguese = "Venha me ver na lapidaria... entenderá o que eu estou dizendo.",
                TraditionalChinese = "來石匠的店裡找我，讓我給<%g 你 | 妳 %>看看我剛才說的那些。",
                SimplifiedChinese = "去石匠铺里找我，<%g 你 | 妳 %>就会明白我说的是什么意思。",
                Korean = "석공의 가게 안에서 만나자. 그러면 내가 무슨 말을 하는 건지 직접 보여줄게.",
                Russian = "Зайди ко мне в мастерскую каменщика, и я покажу тебе, что имею в виду.",
                Japanese = "石工の工房に来て。どういうことか見せてあげる。",
                Polish = "Spotkaj się ze mną w zakładzie kamieniarskim, a pokażę ci, co mam na myśli.",
                Turkish = "",
            },
        };

        private static readonly SpokenMarketLine _retalkLine2 = new SpokenMarketLine
        {
            ActionGuid = RetalkLine2,
            LineName = "npcElsaSacramentMarketplaceRetalk_Line2",
            MessageId = "CrucibleRestoration.SpokenMarket.Retalk_Line2",
            SourceMessageId = "NPCs.quests.holdstates.elsa.inTheCrytpsAfterMountainGateBreach.interaction1Line3",
            SourceBuild = "27544212",
            SlotDurationMs = 3950,
            AudioDurationMs = 2210,
            AudioEventGuid = null,
            ExpectedWwiseEventId = 3659293234u,
            Texts = new SpokenMarketTexts
            {
                English = "Anything worth happening has already happened.",
                French = "Tout ce qui en vaut la peine s'est déjà produit.",
                Italian = "Ogni evento degno di nota è già avvenuto.",
                German = "Alles Wesentliche ist bereits geschehen.",
                Spanish = "Las cosas importantes que tenían que pasar ya han pasado.",
                BrazilianPortuguese = "Qualquer coisa que valha a pena acontecer, já aconteceu.",
                TraditionalChinese = "任何會發生的事情都發生了。",
                SimplifiedChinese = "所有该发生的已经发生。",
                Korean = "중요한 건 과거에 무슨 일이 있었느냐지.",
                Russian = "Все, что имеет значение, уже произошло.",
                Japanese = "価値あることは既に起きてるし。",
                Polish = "Wszystko, co istotne, już się wydarzyło.",
                Turkish = "Olmaya değer ne varsa çoktan olup bitti zaten.",
            },
        };

        private static readonly SpokenMarketLine _retalkLine3 = new SpokenMarketLine
        {
            ActionGuid = RetalkLine3,
            LineName = "npcElsaSacramentMarketplaceRetalk_Line3",
            MessageId = "CrucibleRestoration.SpokenMarket.Retalk_Line3",
            SourceMessageId = "NPCs.quests.holdstates.elsa.inTheCrytpsAfterMountainGateBreach.interaction1Line4",
            SourceBuild = "27544212",
            SlotDurationMs = 4900,
            AudioDurationMs = 4674,
            AudioEventGuid = null,
            ExpectedWwiseEventId = 3250213289u,
            Texts = new SpokenMarketTexts
            {
                English = "If the present mattered as much as the past, someone would’ve carved it in stone.",
                French = "Si le présent avait autant d'importance que le passé, quelqu'un l'aurait gravé dans la pierre.",
                Italian = "Se il presente fosse rilevante quanto il passato, qualcuno l'avrebbe scolpito nella pietra.",
                German = "Wenn die Gegenwart so wichtig wäre wie die Vergangenheit, hätte sie jemand in Stein gemeißelt.",
                Spanish = "Si el presente importase tanto como el pasado, alguien lo habría grabado en piedra.",
                BrazilianPortuguese = "Se o presente importasse tanto quanto o passado, alguém já o teria gravado em pedra.",
                TraditionalChinese = "如果現在與過往同等重要，就會有人把現在刻在石頭上了。",
                SimplifiedChinese = "如果现在和过去一样重要，那为什么没人把它们也刻在石头上？",
                Korean = "현재가 과거만큼 중요하다면... 누가 현재를 돌에다 새겨 놓지 않았겠어?",
                Russian = "Если бы настоящее имело такое же значение, как и прошлое, кто-нибудь уже высек бы его в камне.",
                Japanese = "過去と同じくらい今が大事なら、誰かがそれを石に刻み込んでるはず。",
                Polish = "Gdyby teraźniejszość była tak samo ważna jak przeszłość, ktoś by ją wyrył w kamieniu.",
                Turkish = "Şimdiki zaman geçmiş kadar mühim olsa birileri zahmet edip onu da taşa kazırdı.",
            },
        };

        public static readonly IReadOnlyList<SpokenMarketLine> AllLines = new[]
        {
            _endGameLine1,
            _endGameLine2,
            _endGameLine3,
            _endGameLine4,
            _retalkLine1,
            _retalkLine2,
            _retalkLine3,
        };

        public static bool TryGetLine(EchoTrialConfig config, long actionGuid, out SpokenMarketLine line)
        {
            if (config == null || !config.StoryEntrance)
            {
                line = null;
                return false;
            }

            return TryGetLine(actionGuid, out line);
        }

        public static bool TryGetLine(long actionGuid, out SpokenMarketLine line)
        {
            line = actionGuid switch
            {
                EndGameLine1 => _endGameLine1,
                EndGameLine2 => _endGameLine2,
                EndGameLine3 => _endGameLine3,
                EndGameLine4 => _endGameLine4,
                RetalkLine1 => _retalkLine1,
                RetalkLine2 => _retalkLine2,
                RetalkLine3 => _retalkLine3,
                _ => null,
            };
            return line != null;
        }

        /// <summary>
        /// Converts a System.Guid into the two 64-bit halves expected by Il2CppMoon.SerializableGuid(ulong, ulong),
        /// matching Microsoft's mixed-endian 16-byte layout stored in OpenBeta SoundbanksTable.bytes.
        /// </summary>
        public static (ulong Data1, ulong Data2) ToSerializableGuidParts(Guid guid)
        {
            byte[] bytes = guid.ToByteArray();
            return (BitConverter.ToUInt64(bytes, 0), BitConverter.ToUInt64(bytes, 8));
        }
    }
}

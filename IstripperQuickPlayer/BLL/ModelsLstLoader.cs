using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using IStripperQuickPlayer.DataModel;
using static IStripperQuickPlayer.DataModel.Enums;
using System.Xml;
using Microsoft.Win32;
using System.Globalization;
using System.Diagnostics;
using NodaTime;

namespace IStripperQuickPlayer.BLL
{
    internal class ModelsLstLoader
    {
        private readonly bool loadCardImages;

        internal ModelsLstLoader(bool loadCardImages = true)
        {
            this.loadCardImages = loadCardImages;
        }

        internal readonly record struct ZeroClipCard(
            string Tag, string Section, int Index, long CardOffset,
            long ClipCountOffset, bool InCollection, bool Downloaded,
            bool Enabled, bool Hidden);

        internal int LibraryDeclaredCards { get; private set; }
        internal int MarketDeclaredCards { get; private set; }
        internal int LibraryParsedCards { get; private set; }
        internal int MarketParsedCards { get; private set; }
        internal int LibraryCardsWithClips { get; private set; }
        internal int MarketCardsWithClips { get; private set; }
        internal long BytesRead { get; private set; }
        internal long CatalogueLength { get; private set; }
        internal List<ZeroClipCard> ZeroClipCards { get; } = [];

        //load the models.lst file
        internal Int16 LoadModels(Action<int>? reportLoadedCards = null)
        {
            MetadataDiagnostics.Begin();
            try
            {
            Int16 modelsLoaded = -1;
            string parseSection = "header";
            int parseIndex = -1;
            string parseCard = "";
            long parseCardOffset = 0;
            int parseClipIndex = -1;
            int parseClipCount = -1;
            //ImageList largeimagelist = new ImageList();
            //largeimagelist.ImageSize = new Size(130,180);
            //largeimagelist.ColorDepth = ColorDepth.Depth32Bit;
            string dataPath = getDataFolderPath();
            string cataloguePath = Path.Combine(dataPath, "models.lst");
            var style = NumberStyles.AllowDecimalPoint;
            var culture = CultureInfo.CreateSpecificCulture(CultureInfo.CurrentCulture.Name);
            culture.NumberFormat.NumberDecimalSeparator = ".";
            if (File.Exists(cataloguePath))
            {
                
                using (var stream = File.Open(cataloguePath, FileMode.Open))
                {
                    try
                    {
                        using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
                        {
                            Datastore.versionnumber = getInt32(reader);
                            Datastore.numberOfCards = getInt32(reader);
                            LibraryDeclaredCards = Datastore.numberOfCards;

                            char fc = '\u0092';
                            char nc = '\'';

                            for (int c = 0; c < Datastore.numberOfCards; c++)
                            {
                            parseSection = "library";
                            parseIndex = c;
                            parseCard = "";
                            parseCardOffset = stream.Position;
                            parseClipIndex = -1;
                            parseClipCount = -1;
                            ModelCard card = new ModelCard();
                            int cardTextLen = getInt32(reader);
                            card.name = getString(reader, cardTextLen).Replace(fc,nc);
                            parseCard = card.name;
                            Debug.WriteLine(">" + card.name);
                            card.datePurchased = getDate(reader);
                            card.collection = getCollectionType(card.name);
                            card.a = reader.ReadByte();
                            card.b = reader.ReadByte();

                            byte codebyte = reader.ReadByte();
                            card.flag10 = Convert.ToBoolean(codebyte & 1);
                            card.flag11 =  Convert.ToBoolean(codebyte & 2);
                            card.cardHidden = Convert.ToBoolean(codebyte & 4);
                            card.flag13 = Convert.ToBoolean(codebyte & 8);
                            card.flag14 = Convert.ToBoolean(codebyte & 16);
                            card.cardDownloaded = Convert.ToBoolean(codebyte & 32);
                            card.inCollection = Convert.ToBoolean(codebyte & 64);
                            card.updateAvailable = Convert.ToBoolean(codebyte & 128);

                            
                            codebyte = reader.ReadByte();
                            card.flag20 = Convert.ToBoolean(codebyte & 1);
                            card.flag21 =  Convert.ToBoolean(codebyte & 2);
                            card.isNew = Convert.ToBoolean(codebyte & 4);
                            card.specialSelection = Convert.ToBoolean(codebyte & 8);
                            card.cardDownloaded2 = Convert.ToBoolean(codebyte & 16);
                            card.flag25 = Convert.ToBoolean(codebyte & 32);
                            card.flag26 = Convert.ToBoolean(codebyte & 64);
                            card.cardEnabled = Convert.ToBoolean(codebyte & 128);

                            card.c = reader.ReadByte();
                            card.d = reader.ReadByte();
                            card.e = reader.ReadByte();
                            card.f = reader.ReadByte();
                            if (Datastore.versionnumber > 281) card.ff = reader.ReadInt32();
                            card.folderSize = getInt32(reader);
                            card.g = reader.ReadByte();
                            card.h = reader.ReadByte();
                            card.i = reader.ReadByte();
                            card.j = reader.ReadByte();
                            card.k = reader.ReadByte();
                            card.l = reader.ReadByte();
                            card.m = reader.ReadByte();
                            card.n = reader.ReadByte();
                            card.o = reader.ReadByte();
                            if (Datastore.versionnumber > 281) card.oo = reader.ReadByte();
                            card.timesPlayed = getInt32(reader);
                            int cardrescode = getInt32(reader);
                            card.resolution = getResolution(cardrescode); 
                            int bestrescode = getInt32(reader);
                            card.bestResolution = getBestResolution(bestrescode);
                            int newresavailable = getInt32(reader);
                            card.p = reader.ReadByte();
                            card.q = reader.ReadByte();
                            card.r = reader.ReadByte();
                            card.s = reader.ReadByte();

                            card.XML = loadCardXML(dataPath, card.name);
                            if (card.XML != null)
                            {
                                card.description = getXMLValue(card, "description");
                                card.outfit = getXMLValue(card, "outfit").Replace(fc,nc);
                                card.hair =  getXMLValue(card, "hair");
                                var d = 0M;
                                Decimal.TryParse(getXMLValue(card, "rate"), style, culture, out d);
                                card.rating=d;
                                card.hotnessLevel =  getXMLValue(card, "level");
                                int fcnt = 0;
                                int.TryParse(getXMLValue(card, "duration"), out fcnt);
                                card.frameCount = fcnt;
                                card.xmlSize = getXMLValue(card, "size");
                                card.modelName = getXMLValue(card, "name");
                                string age = getXMLValue(card, "age");
                                decimal.TryParse(age, style, culture,
                                    out card.modelAge);
                                if (card.modelAge > 50) card.modelAge = 50;
                                if (loadCardImages)
                                    card.image = LoadCardImage(card, dataPath);
                            }

                            ApplyStaticProperties(card);
                            //read properties to model
                            ApplyReleaseProperties(card);
                            
                            //Recover invalid ages from release date and birth date.
                            if (card.modelAge <= 0 && card.birthdate != null &&
                                card.dateReleased != default)
                            {
                                var rel = LocalDateTime.FromDateTime(card.dateReleased);
                                var birth = LocalDateTime.FromDateTime((DateTime)card.birthdate);
                                Period period = Period.Between(birth, rel, PeriodUnits.Years);

                                card.modelAge = (int)period.Years;
                            }
                            //loop through clips
                            long clipCountOffset = stream.Position;
                            int clipCount = getInt32(reader);
                            parseClipCount = clipCount;
                            for (int i = 0; i < clipCount; i++)
                            {
                                parseClipIndex = i;
                                ModelClip clip = new ModelClip();
                                int s = getInt32(reader);
                                clip.clipNumber = i;
                                clip.clipName = getStringUnicode(reader, s);
                                int sequence = getInt32(reader);
                                int transitionType = getInt32(reader);
                                clip.hotnessCode = (HotnessCode)getInt32(reader);

                                byte byte4 = reader.ReadByte();
                                codebyte = reader.ReadByte();  
                                byte byte3 = codebyte;
                                bool glass = Convert.ToBoolean(codebyte & 1);
                                codebyte = reader.ReadByte();
                                byte byte2 = codebyte;
                                bool isSC = Convert.ToBoolean(codebyte & 1);
                                bool cageClip = Convert.ToBoolean(codebyte & 2);
                                bool onTop = Convert.ToBoolean(codebyte & 4);
                                bool dryStart = Convert.ToBoolean(codebyte & 8);
                                bool deadEnd = Convert.ToBoolean(codebyte & 16);
                                bool magicStart = Convert.ToBoolean(codebyte & 32);
                                bool magicEnd = Convert.ToBoolean(codebyte & 64);
                                bool nudeStart = Convert.ToBoolean(codebyte & 128);
                                codebyte = reader.ReadByte();
                                byte byte1 = codebyte;
                                bool onBar = Convert.ToBoolean(codebyte & 1);
                                bool behindBar = Convert.ToBoolean(codebyte & 2);
                                bool poleDance = Convert.ToBoolean(codebyte & 4);
                                bool fullLegs = Convert.ToBoolean(codebyte & 8);
                                bool withSign = Convert.ToBoolean(codebyte & 16);
                                bool withProp = Convert.ToBoolean(codebyte & 32);
                                bool fromSide = Convert.ToBoolean(codebyte & 64);
                                clip.size = getInt32(reader);
                                clip.scCode = getInt32(reader);
                                clip.isEnabled = Convert.ToBoolean(getInt32(reader));
                                clip.clipType = "";
                                bool standingClip = !(cageClip || onTop || onBar || behindBar); 
                                if (standingClip) clip.clipType += ", Standing";
                                if (cageClip) clip.clipType += ", Cage";
                                if (onBar) clip.clipType += ", Table";
                                if (behindBar) clip.clipType += ", BehindTable";
                                if (onTop) clip.clipType += ", Swing";
                                if (poleDance) clip.clipType += ", Pole";
                                if (glass) clip.clipType += ", Glass";
                                if (withSign) clip.clipType += ", With Sign";
                                if (withProp) clip.clipType += ", With Prop";
                                if (fullLegs) clip.clipType += ", Full Legs";
                                if (fromSide) clip.clipType += ", From Side";
                                if (clip.clipType != "") clip.clipType = clip.clipType.Substring(2);
                                //skip an unused int
                                int unused = getInt32(reader);
                                if (card.clips != null) card.clips.Add(clip);
                            }
                            if (card.clips != null && card.clips.Count > 0) 
                            {
                                RecordUnresolvedMetadata(card);
                                LibraryCardsWithClips++;
                                if (Datastore.modelcards != null)
                                { 
                                    Datastore.modelcards.Add(card);                            
                                    reportLoadedCards?.Invoke(Datastore.modelcards.Count);
                                }
                            }
                            else
                            {
                                ZeroClipCards.Add(new(
                                    card.name, "library", c, parseCardOffset,
                                    clipCountOffset, card.inCollection == true,
                                    card.cardDownloaded == true ||
                                        card.cardDownloaded2 == true,
                                    card.cardEnabled == true,
                                    card.cardHidden == true));
                                Debug.WriteLine(card.name);
                            }
                            LibraryParsedCards++;
                        }

                        int readCards = Datastore.numberOfCards;
                        int numberofmarketcards = getInt32(reader);
                        MarketDeclaredCards = numberofmarketcards;
                        if (numberofmarketcards > 0)
                        {
                            Datastore.numberOfCards += numberofmarketcards;
                            for (int c = readCards; c < Datastore.numberOfCards; c++)
                            {
                                parseSection = "market";
                                parseIndex = c - readCards;
                                parseCard = "";
                                parseCardOffset = stream.Position;
                                parseClipIndex = -1;
                                parseClipCount = -1;
                                ModelCard card = new ModelCard();
                                int cardTextLen = getInt32(reader);
                                card.name = getString(reader, cardTextLen).Replace(fc, nc);
                                parseCard = card.name;
                                Debug.WriteLine(">" + card.name);
                                card.datePurchased = getDate(reader);
                                card.collection = getCollectionType(card.name);
                                card.a = reader.ReadByte();
                                card.b = reader.ReadByte();

                                byte codebyte = reader.ReadByte();
                                card.flag10 = Convert.ToBoolean(codebyte & 1);
                                card.flag11 = Convert.ToBoolean(codebyte & 2);
                                card.cardHidden = Convert.ToBoolean(codebyte & 4);
                                card.flag13 = Convert.ToBoolean(codebyte & 8);
                                card.flag14 = Convert.ToBoolean(codebyte & 16);
                                card.cardDownloaded = Convert.ToBoolean(codebyte & 32);
                                card.inCollection = Convert.ToBoolean(codebyte & 64);
                                card.updateAvailable = Convert.ToBoolean(codebyte & 128);


                                codebyte = reader.ReadByte();
                                card.flag20 = Convert.ToBoolean(codebyte & 1);
                                card.flag21 = Convert.ToBoolean(codebyte & 2);
                                card.isNew = Convert.ToBoolean(codebyte & 4);
                                card.specialSelection = Convert.ToBoolean(codebyte & 8);
                                card.cardDownloaded2 = Convert.ToBoolean(codebyte & 16);
                                card.flag25 = Convert.ToBoolean(codebyte & 32);
                                card.flag26 = Convert.ToBoolean(codebyte & 64);
                                card.cardEnabled = Convert.ToBoolean(codebyte & 128);

                                card.c = reader.ReadByte();
                                card.d = reader.ReadByte();
                                card.e = reader.ReadByte();
                                card.f = reader.ReadByte();
                                if (Datastore.versionnumber > 281) card.ff = reader.ReadInt32();
                                card.folderSize = getInt32(reader);
                                card.g = reader.ReadByte();
                                card.h = reader.ReadByte();
                                card.i = reader.ReadByte();
                                card.j = reader.ReadByte();
                                card.k = reader.ReadByte();
                                card.l = reader.ReadByte();
                                card.m = reader.ReadByte();
                                card.n = reader.ReadByte();
                                card.o = reader.ReadByte();
                                if (Datastore.versionnumber > 281) card.oo = reader.ReadByte();
                                card.timesPlayed = getInt32(reader);
                                int cardrescode = getInt32(reader);
                                card.resolution = getResolution(cardrescode);
                                int bestrescode = getInt32(reader);
                                card.bestResolution = getBestResolution(bestrescode);
                                int newresavailable = getInt32(reader);
                                card.p = reader.ReadByte();
                                card.q = reader.ReadByte();
                                card.r = reader.ReadByte();
                                card.s = reader.ReadByte();

                                card.XML = loadCardXML(dataPath,
                                    card.name.Split(new char[] { '-' }).First());
                                if (card.XML != null)
                                {
                                    card.description = getXMLValue(card, "description");
                                    card.outfit = getXMLValue(card, "outfit").Replace(fc, nc);
                                    card.hair = getXMLValue(card, "hair");
                                    var d = 0M;
                                    Decimal.TryParse(getXMLValue(card, "rate"), style, culture, out d);
                                    card.rating = d;
                                    card.hotnessLevel = getXMLValue(card, "level");
                                    int fcnt = 0;
                                    int.TryParse(getXMLValue(card, "duration"), out fcnt);
                                    card.frameCount = fcnt;
                                    card.xmlSize = getXMLValue(card, "size");
                                    card.modelName = getXMLValue(card, "name");
                                    string age = getXMLValue(card, "age");
                                    decimal.TryParse(age, style, culture,
                                        out card.modelAge);
                                    if (card.modelAge > 50) card.modelAge = 50;
                                    if (loadCardImages)
                                        card.image = LoadCardImage(card, dataPath);
                                }

                                ApplyStaticProperties(card);
                                //read properties to model
                                ApplyReleaseProperties(card);

                                //Recover invalid ages from release date and birth date.
                                if (card.modelAge <= 0 && card.birthdate != null &&
                                    card.dateReleased != default)
                                {
                                    var rel = LocalDateTime.FromDateTime(card.dateReleased);
                                    var birth = LocalDateTime.FromDateTime((DateTime)card.birthdate);
                                    Period period = Period.Between(birth, rel, PeriodUnits.Years);

                                    card.modelAge = (int)period.Years;
                                }
                                //loop through clips
                                long clipCountOffset = stream.Position;
                                int clipCount = getInt32(reader);
                                parseClipCount = clipCount;
                                for (int i = 0; i < clipCount; i++)
                                {
                                    parseClipIndex = i;
                                    ModelClip clip = new ModelClip();
                                    int s = getInt32(reader);
                                    clip.clipNumber = i;
                                    clip.clipName = getStringUnicode(reader, s);
                                    int sequence = getInt32(reader);
                                    int transitionType = getInt32(reader);
                                    clip.hotnessCode = (HotnessCode)getInt32(reader);

                                    byte byte4 = reader.ReadByte();
                                    codebyte = reader.ReadByte();
                                    byte byte3 = codebyte;
                                    bool glass = Convert.ToBoolean(codebyte & 1);
                                    codebyte = reader.ReadByte();
                                    byte byte2 = codebyte;
                                    bool isSC = Convert.ToBoolean(codebyte & 1);
                                    bool cageClip = Convert.ToBoolean(codebyte & 2);
                                    bool onTop = Convert.ToBoolean(codebyte & 4);
                                    bool dryStart = Convert.ToBoolean(codebyte & 8);
                                    bool deadEnd = Convert.ToBoolean(codebyte & 16);
                                    bool magicStart = Convert.ToBoolean(codebyte & 32);
                                    bool magicEnd = Convert.ToBoolean(codebyte & 64);
                                    bool nudeStart = Convert.ToBoolean(codebyte & 128);
                                    codebyte = reader.ReadByte();
                                    byte byte1 = codebyte;
                                    bool onBar = Convert.ToBoolean(codebyte & 1);
                                    bool behindBar = Convert.ToBoolean(codebyte & 2);
                                    bool poleDance = Convert.ToBoolean(codebyte & 4);
                                    bool fullLegs = Convert.ToBoolean(codebyte & 8);
                                    bool withSign = Convert.ToBoolean(codebyte & 16);
                                    bool withProp = Convert.ToBoolean(codebyte & 32);
                                    bool fromSide = Convert.ToBoolean(codebyte & 64);
                                    clip.size = getInt32(reader);
                                    clip.scCode = getInt32(reader);
                                    clip.isEnabled = Convert.ToBoolean(getInt32(reader));
                                    clip.clipType = "";
                                    bool standingClip = !(cageClip || onTop || onBar || behindBar);
                                    if (standingClip) clip.clipType += ", Standing";
                                    if (cageClip) clip.clipType += ", Cage";
                                    if (onBar) clip.clipType += ", Table";
                                    if (behindBar) clip.clipType += ", BehindTable";
                                    if (onTop) clip.clipType += ", Swing";
                                    if (poleDance) clip.clipType += ", Pole";
                                    if (glass) clip.clipType += ", Glass";
                                    if (withSign) clip.clipType += ", With Sign";
                                    if (withProp) clip.clipType += ", With Prop";
                                    if (fullLegs) clip.clipType += ", Full Legs";
                                    if (fromSide) clip.clipType += ", From Side";
                                    if (clip.clipType != "") clip.clipType = clip.clipType.Substring(2);
                                    //skip an unused int
                                    int unused = getInt32(reader);
                                    if (card.clips != null) card.clips.Add(clip);
                                }
                                if (card.clips != null && card.clips.Count > 0)
                                {
                                    RecordUnresolvedMetadata(card);
                                    MarketCardsWithClips++;
                                    if (Datastore.modelcards != null)
                                    {
                                        card.name = card.name.Split("-")[0];
                                        Datastore.modelcards.Add(card);
                                        reportLoadedCards?.Invoke(Datastore.modelcards.Count);
                                    }
                                }
                                else
                                {
                                    ZeroClipCards.Add(new(
                                        card.name, "market", c - readCards,
                                        parseCardOffset, clipCountOffset,
                                        card.inCollection == true,
                                        card.cardDownloaded == true ||
                                            card.cardDownloaded2 == true,
                                        card.cardEnabled == true,
                                        card.cardHidden == true));
                                    Debug.WriteLine(card.name);
                                }
                                MarketParsedCards++;
                            }
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        MetadataDiagnostics.Record(parseCard,
                            "models catalogue", "catalogue parsing failed",
                            exception: exception);
                        exception.Data["ModelsLstPosition"] = stream.Position;
                        exception.Data["ModelsLstLength"] = stream.Length;
                        exception.Data["ModelsLstSection"] = parseSection;
                        exception.Data["ModelsLstCardIndex"] = parseIndex;
                        exception.Data["ModelsLstCard"] = parseCard;
                        exception.Data["ModelsLstCardOffset"] = parseCardOffset;
                        exception.Data["ModelsLstClipIndex"] = parseClipIndex;
                        exception.Data["ModelsLstClipCount"] = parseClipCount;
                        CaptureFailureBytes(
                            exception, stream, parseCardOffset);
                        throw;
                    }
                    finally
                    {
                        BytesRead = stream.Position;
                        CatalogueLength = stream.Length;
                    }
                }
            }
            else
            {
                MetadataDiagnostics.Record(null, "models catalogue",
                    "models.lst was not found");
            }
            
            return modelsLoaded;
            }
            finally
            {
                MetadataDiagnostics.Complete(Datastore.versionnumber);
            }
        }

        private static void CaptureFailureBytes(
            Exception exception, Stream stream, long cardOffset)
        {
            if (!stream.CanRead || !stream.CanSeek)
                return;

            long failureOffset = stream.Position;
            try
            {
                const int MaxRecordBytes = 512 * 1024;
                long recordStart = Math.Clamp(cardOffset, 0, failureOffset);
                long recordEnd = Math.Min(stream.Length, failureOffset + 4096);
                long captureStart = Math.Max(
                    recordStart, recordEnd - MaxRecordBytes);
                int captureLength = checked((int)(recordEnd - captureStart));
                byte[] record = new byte[captureLength];
                stream.Position = captureStart;
                stream.ReadExactly(record);
                exception.Data["ModelsLstRawStart"] = captureStart;
                exception.Data["ModelsLstRawLength"] = captureLength;
                exception.Data["ModelsLstRawIncludesCardStart"] =
                    captureStart == recordStart;
                exception.Data["ModelsLstRawBase64"] =
                    Convert.ToBase64String(record);

                // ponytail: 512 bytes is enough to inspect the failing field;
                // request models.lst if corruption began outside this window.
                long hexStart = Math.Max(0, failureOffset - 256);
                int hexLength = checked((int)Math.Min(
                    stream.Length - hexStart, 512));
                byte[] context = new byte[hexLength];
                stream.Position = hexStart;
                stream.ReadExactly(context);
                exception.Data["ModelsLstHexStart"] = hexStart;
                exception.Data["ModelsLstFailureHex"] =
                    Convert.ToHexString(context);
            }
            catch (Exception captureException)
            {
                exception.Data["ModelsLstRawCaptureError"] =
                    captureException.Message;
            }
            finally
            {
                try
                {
                    stream.Position = failureOffset;
                }
                catch
                {
                    // Preserve the original parse failure.
                }
            }
        }

        private void ApplyStaticProperties(ModelCard card)
        {
            CardProperties? cardProperties =
                StaticPropertiesLoader.getCardByID(card.name);
            ModelProperties? modelProperties;
            if (cardProperties != null)
            {
                if (string.IsNullOrWhiteSpace(card.outfit))
                    card.outfit = cardProperties.outfit;
                if (string.IsNullOrWhiteSpace(card.hair))
                    card.hair = cardProperties.hair;
                card.tags = cardProperties.tags;
                card.ethnicity = cardProperties.ethnicity;
                card.exclusive = cardProperties.exclusive;
                card.numgirls = cardProperties.numgirls;
                card.modelId = cardProperties.modelID;
                card.modelName = GetModelsString(card.modelId);
                DateTime.TryParse(cardProperties.datesh, out card.dateShow);
                modelProperties = StaticPropertiesLoader.getModelByID(
                    cardProperties.modelID.Split(',')[0]);
            }
            else
            {
                modelProperties =
                    StaticPropertiesLoader.getModelByName(card.modelName);
                card.modelId = modelProperties?.Name;
            }

            modelProperties ??=
                StaticPropertiesLoader.getModelByName(card.modelName);
            if (modelProperties == null)
                return;
            card.bust = modelProperties.Bust;
            card.waist = modelProperties.Waist;
            card.hips = modelProperties.Hips;
            card.height = modelProperties.Height;
            card.city = modelProperties.City;
            card.country = modelProperties.Country;
            card.birthdate = modelProperties.Birthdate == default
                ? null : modelProperties.Birthdate;
        }

        private static void ApplyReleaseProperties(ModelCard card)
        {
            CardProperties2? properties =
                PropertiesLoader.getCardByID(card.name);
            if (properties?.HasReleaseDate == true)
                card.dateReleased = properties.daterel;
            else if (card.dateShow != default)
                card.dateReleased = card.dateShow.AddMonths(2);
        }

        private static void RecordUnresolvedMetadata(ModelCard card)
        {
            var missing = GetMissingMetadata(card);
            if (!missing.ModelName && !missing.Outfit && !missing.Age &&
                !missing.Height && !missing.ReleaseDate)
                return;

            string? cardXml = card.XML?.OuterXml ??
                StaticPropertiesLoader.getCardXmlByID(card.name) ??
                PropertiesLoader.getCardXmlByID(card.name);
            string? modelXml = null;
            if (missing.Age || missing.Height)
            {
                if (!string.IsNullOrWhiteSpace(card.modelId))
                    modelXml = StaticPropertiesLoader.getModelXmlByID(
                        card.modelId.Split(',')[0]);
                modelXml ??=
                    StaticPropertiesLoader.getModelXmlByName(card.modelName);
            }

            if (missing.ModelName)
                MetadataDiagnostics.Record(card.name, "final card metadata",
                    "model name remains missing after fallbacks",
                    modelId: card.modelId, xmlContext: cardXml);
            if (missing.Outfit)
                MetadataDiagnostics.Record(card.name, "final card metadata",
                    "outfit remains missing after fallbacks",
                    modelId: card.modelId, modelName: card.modelName,
                    xmlContext: cardXml);
            if (missing.Age)
                MetadataDiagnostics.Record(card.name, "final model metadata",
                    "age remains missing or invalid after fallbacks",
                    modelId: card.modelId, modelName: card.modelName,
                    xmlContext: modelXml ?? cardXml);
            if (missing.Height)
                MetadataDiagnostics.Record(card.name, "final model metadata",
                    "height remains missing or invalid after fallbacks",
                    modelId: card.modelId, modelName: card.modelName,
                    xmlContext: modelXml ?? cardXml);
            if (missing.ReleaseDate)
                MetadataDiagnostics.Record(card.name, "final card metadata",
                    "release date remains missing after fallbacks",
                    modelId: card.modelId, modelName: card.modelName,
                    xmlContext: PropertiesLoader.getCardXmlByID(card.name) ??
                        cardXml);
        }

        internal static bool VerifyMetadataFallbackDiagnostics()
        {
            ModelCard resolved = new()
            {
                name = "test",
                modelName = "Model",
                outfit = "Outfit",
                modelAge = 25,
                height = "1.70",
                dateReleased = new DateTime(2026, 1, 1)
            };
            return GetMissingMetadata(resolved) ==
                    (false, false, false, false, false) &&
                GetMissingMetadata(new ModelCard()) ==
                    (true, true, true, true, true);
        }

        private static (bool ModelName, bool Outfit, bool Age, bool Height,
            bool ReleaseDate) GetMissingMetadata(ModelCard card)
        {
            bool validHeight = decimal.TryParse(card.height,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal height) &&
                height > 0;
            return (string.IsNullOrWhiteSpace(card.modelName),
                string.IsNullOrWhiteSpace(card.outfit), card.modelAge <= 0,
                !validHeight, card.dateReleased == default);
        }

        private string GetModelsString(string? card_modelId)
        {
            if (card_modelId == null) return "";        
            var modelIDs = card_modelId.Split(",");
            string modelName = "";
            foreach(var cm in modelIDs)
            { 
                //var m = StaticPropertiesLoader.getModelByID(cm);
                var d = StaticPropertiesLoader.getBioByID(cm);
                if (d == null) continue;
                if (modelName != "")
                    modelName += " &_" + d.Name;
                else
                    modelName = d.Name;
            }
            return PascalCase(modelName);    
        }
        public string PascalCase(string word)
        {
            return string.Join(" " , word.Split('_')
                         .Select(w => w.Trim())
                         .Where(w => w.Length > 0)
                         .Select(w => w.Substring(0,1).ToUpper() + w.Substring(1).ToLower()));
        }

        internal static ModelCard? LoadNowPlayingCard(string tag)
        {
            if (tag.Length == 0 || !tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                return null;
            var xml = loadCardXML(getDataFolderPath(), tag);
            return new ModelCard
            {
                name = tag,
                modelName = xml?.GetElementsByTagName("name")[0]?.InnerText,
                outfit = xml?.GetElementsByTagName("outfit")[0]?.InnerText ?? tag
            };
        }

        internal static Image? LoadCardImage(ModelCard card) =>
            LoadCardImage(card, getDataFolderPath());

        private static Image? LoadCardImage(ModelCard card, string localapp)
        {

            Image? image = null;
            string fullpath = card.imagefile ?? "";
            if (!File.Exists(fullpath))
                fullpath = Path.Combine(localapp, card.name.Split(new char[] { '-' }).First(), card.name + ".jpg");
            if (!File.Exists(fullpath)) {
                fullpath = Path.Combine(localapp, card.name.Split(new char[] { '-' }).First(), card.name + "c.jpg");
                if (!File.Exists(fullpath))
                {
                    fullpath = Path.Combine(localapp, card.name.Split(new char[] { '-' }).First(), card.name + ".png");
                }
            }
            card.imagefile = fullpath;
            try
            {
                image = Image.FromFile(fullpath);
            }
            catch (Exception)
            {
                //missing an image?
            }
            return image;
        }

        private string getXMLValue(ModelCard card, string variable)
        {
            try
            {
                if (card.XML == null) return "";
                var elements = card.XML.GetElementsByTagName(variable);
                if (elements == null || elements.Count == 0 || elements[0] == null) return "";
                var e = elements[0];
                if (e == null) return "";
                return e.InnerText;
            }
            catch (Exception exception)
            {
                MetadataDiagnostics.Record(card.name,
                    $"card XML/{variable}", "value could not be read",
                    exception: exception,
                    xmlContext: card.XML?.OuterXml);

                return "";
            }

            
        }

        private static XmlDocument? loadCardXML(string localapp, string cardnumber)
        {
            string fullpath = Path.Combine(localapp, cardnumber, cardnumber + ".xml");
            try
            {
                XmlDocument doc = new() { XmlResolver = null };
                doc.Load(fullpath);
                return doc;
            }
            catch (Exception)
            {
                Console.WriteLine("no cardXML for " + cardnumber);
            }
            return null;
        }

        private CardResolutionType getResolution(int cardrescode)
        {
            switch (cardrescode)
            {
                case 1:
                    return CardResolutionType.lowest;
                case 2:
                    return CardResolutionType.low;
                case 3:
                    return CardResolutionType.medium;
                case 4:
                    return CardResolutionType.high;
                case 5:
                    return CardResolutionType.highest;
                default:
                    return CardResolutionType.unknown;
                  
            }
        }

        private CardResolutionType getBestResolution(int cardrescode)
        {
            switch (cardrescode)
            {
                case >=16:
                    return CardResolutionType.highest;
                case >=8:
                    return CardResolutionType.high;
                case >=4:
                    return CardResolutionType.medium;
                case >=2:
                    return CardResolutionType.low;
                case 1:
                    return CardResolutionType.lowest;
                default:
                    return CardResolutionType.unknown;
                  
            }
        }

        private CollectionType getCollectionType(string cardnumber)
        {
            char b = cardnumber[0];
            switch (b)
            {
                case 'a':
                    return CollectionType.IStripperClassic;
                case 'b':
                    return CollectionType.VirtuaGuy;
                case 'c':
                   return CollectionType.DeskBabes;
                case 'd':
                    return CollectionType.VGClassic;
                case 'e':  
                    return CollectionType.IStripper;
                case 'f':
                    return CollectionType.IStripperXXX;
                case 'g':
                    return CollectionType.TradingCard;
                default:
                    return CollectionType.Undefined;
            }
        }

        private string getString(BinaryReader reader, int strlen)
        {
            byte[] b = reader.ReadBytes(strlen);
            return System.Text.Encoding.Default.GetString(b);
        }
               
        private string getStringUnicode(BinaryReader reader, int strlen)
        {
            byte[] b = reader.ReadBytes(strlen);
            return System.Text.Encoding.Default.GetString(b.Where((x, i) => i % 2== 1).ToArray());
        }
        private int getInt32(BinaryReader reader)
        {
            byte[] b = reader.ReadBytes(4);
            return b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3];
        }

        private DateTime getDate(BinaryReader reader)
        {
            //string_position = string_position + 2 ' ignore the first 2 bytes because VB doesn't handle dates BC
            //date_offset = Asc(Mid(source_string, string_position, 1)) 'Get #1, string_position, my_byte
            //string_position = string_position + 1
            //date_offset = 256 * date_offset + Asc(Mid(source_string, string_position, 1))  'Get #1, string_position, my_byte
            //string_position = string_position + 1
            //date_from_binary = #11/12/1926# + date_offset
            byte[] b = reader.ReadBytes(4);

            DateTime dt = new DateTime(1926,11,12);
            return dt.AddDays(b[2] << 8 | b[3]);
        }

        private static string getDataFolderPath()
        {            
            RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Totem\vghd\System", false);
            string localapp = "";
            if (key != null)
            {
                var a = key.GetValue("DataPath", "");
                if (a != null)
                { 
                    localapp = a.ToString() ?? "";
                    key.Close();
                }
            }
            return localapp;
        }
    }
}

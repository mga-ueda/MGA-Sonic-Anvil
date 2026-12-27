using System.Xml;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Wwise;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LayerMusicWaapiImporterTests
{
    [Fact]
    public void BuildPlaylistSetArgs_SetsMakeUpGainAndStreamTimingOnEveryTrack()
    {
        var baseDoc = MakeDocument(frames: 1000, path: @"C:\music\bgm_a.wav");
        baseDoc.SetSampleLoop(new WaveSelection(200, 800), markDirty: false);
        var layerDoc = MakeDocument(frames: 1000, path: @"C:\music\bgm_b.wav");

        var plan = LayerMusicPlanBuilder.Build(
            [
                new LayerMusicExportTrackInput(baseDoc, "bgm_a.wav", LayerMusicMixer.BalanceUnity),
                new LayerMusicExportTrackInput(layerDoc, "bgm_b.wav", LayerMusicMixer.BalanceFromDb(-6f)),
            ],
            fadeSeconds: 5,
            additiveLayers: false);

        var wavPaths = new Dictionary<int, string>
        {
            [0] = @"C:\proj\Originals\bgm_a.wav",
            [1] = @"C:\proj\Originals\bgm_b.wav",
        };

        var args = LayerMusicWaapiImporter.BuildPlaylistSetArgs(
            plan,
            @"\Interactive Music Hierarchy\Default Work Unit",
            wavPaths,
            prefetchLengthMs: 600,
            lookAheadTimeMs: 750);

        var objects = Assert.IsType<object[]>(args["objects"]);
        var parentObj = Assert.IsType<Dictionary<string, object?>>(objects[0]);
        var parentChildren = Assert.IsType<object[]>(parentObj["children"]);
        var playlist = Assert.IsType<Dictionary<string, object?>>(parentChildren[0]);
        Assert.Equal("MusicPlaylistContainer", playlist["type"]);
        Assert.Equal("bgm_a", playlist["name"]);

        var segments = Assert.IsType<List<object>>(playlist["children"]);
        Assert.Equal(2, segments.Count);

        var seg0 = Assert.IsType<Dictionary<string, object?>>(segments[0]);
        var seg0Tracks = Assert.IsType<List<object>>(seg0["children"]);
        Assert.Equal(2, seg0Tracks.Count);

        var seg0Track0 = Assert.IsType<Dictionary<string, object?>>(seg0Tracks[0]);
        Assert.Equal("bgm_a", seg0Track0["name"]);
        Assert.Equal(0.0, Convert.ToDouble(seg0Track0["@MakeUpGain"]), precision: 3);
        Assert.Equal(true, seg0Track0["@IsStreamingEnabled"]);
        Assert.Equal(true, seg0Track0["@IsZeroLatency"]);
        Assert.Equal(50, seg0Track0["@LookAheadTime"]);
        Assert.Equal(600, seg0Track0["@PreFetchLength"]);

        var seg0Track1 = Assert.IsType<Dictionary<string, object?>>(seg0Tracks[1]);
        Assert.Equal("bgm_b", seg0Track1["name"]);
        Assert.Equal(-6.0, Convert.ToDouble(seg0Track1["@MakeUpGain"]), precision: 3);
        Assert.Equal(true, seg0Track1["@IsZeroLatency"]);
        Assert.Equal(50, seg0Track1["@LookAheadTime"]);
        Assert.Equal(600, seg0Track1["@PreFetchLength"]);

        var seg1 = Assert.IsType<Dictionary<string, object?>>(segments[1]);
        var seg1Tracks = Assert.IsType<List<object>>(seg1["children"]);
        var seg1Track1 = Assert.IsType<Dictionary<string, object?>>(seg1Tracks[1]);
        Assert.Equal(-6.0, Convert.ToDouble(seg1Track1["@MakeUpGain"]), precision: 3);
        Assert.Equal(false, seg1Track1["@IsZeroLatency"]);
        Assert.Equal(750, seg1Track1["@LookAheadTime"]);
        Assert.False(seg1Track1.ContainsKey("@PreFetchLength"));
    }

    [Fact]
    public void BuildStateGroupSetArgs_WritesFadeSecondsAndStates()
    {
        var group = new LayerMusicStateGroupPlan
        {
            Name = "BattleTheme",
            UsesFallbackName = false,
            StateNames = ["A", "B", "C"],
            DefaultTransitionSeconds = 3.0,
            AdditiveLayers = true,
        };

        var args = LayerMusicWaapiImporter.BuildStateGroupSetArgs(group);
        var objects = Assert.IsType<object[]>(args["objects"]);
        var parentObj = Assert.IsType<Dictionary<string, object?>>(objects[0]);
        Assert.Equal(LayerMusicWaapiImporter.DefaultStateGroupParentPath, parentObj["object"]);
        var children = Assert.IsType<object[]>(parentObj["children"]);
        var sg = Assert.IsType<Dictionary<string, object?>>(children[0]);

        Assert.Equal("StateGroup", sg["type"]);
        Assert.Equal("BattleTheme", sg["name"]);
        Assert.Equal(3.0, sg["@DefaultTransitionTime"]);
        var states = Assert.IsType<List<object>>(sg["children"]);
        Assert.Equal(3, states.Count);
        Assert.Equal("A", Assert.IsType<Dictionary<string, object?>>(states[0])["name"]);
        Assert.Equal("B", Assert.IsType<Dictionary<string, object?>>(states[1])["name"]);
        Assert.Equal("C", Assert.IsType<Dictionary<string, object?>>(states[2])["name"]);
    }

    [Fact]
    public void PatchStateGroupTransitionList_ClearsCustomTransitionsAndVerifies()
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml("""
            <WwiseDocument>
              <States>
                <WorkUnit Name="Default Work Unit">
                  <ChildrenList>
                    <StateGroup Name="BattleTheme" ID="{SG-1}">
                      <ChildrenList>
                        <State Name="A" ID="{ST-A}" />
                        <State Name="B" ID="{ST-B}" />
                      </ChildrenList>
                      <TransitionList>
                        <Transition>
                          <StartState Name="A" ID="{ST-A}" />
                          <EndState Name="B" ID="{ST-B}" />
                          <Time>5</Time>
                        </Transition>
                      </TransitionList>
                    </StateGroup>
                  </ChildrenList>
                </WorkUnit>
              </States>
            </WwiseDocument>
            """);

        var patches = new[]
        {
            new LayerMusicWaapiImporter.StateGroupTransitionPatch("States.wwu", "BattleTheme"),
        };

        LayerMusicWaapiImporter.PatchStateGroupTransitionListInDocument(doc, "States.wwu", patches);
        LayerMusicWaapiImporter.VerifyStateGroupTransitionListInDocument(doc, "States.wwu", patches);

        Assert.Null(doc.SelectSingleNode("//StateGroup[@Name='BattleTheme']/TransitionList"));
    }

    [Fact]
    public void PatchMusicTrackStateVolumes_ExclusiveMode_UnmutesOnlyMatchingState()
    {
        var doc = CreateThreeTrackMusicWwu();
        var stateIds = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["A"] = "{ST-A}",
            ["B"] = "{ST-B}",
            ["C"] = "{ST-C}",
        };
        var ordered = new[] { "A", "B", "C" };
        var patches = new[]
        {
            MakeVolumePatch("{TRK-1}", "bgm_a", stateIds, ordered, "A", additive: false),
            MakeVolumePatch("{TRK-2}", "bgm_b", stateIds, ordered, "B", additive: false),
            MakeVolumePatch("{TRK-3}", "bgm_c", stateIds, ordered, "C", additive: false),
        };

        LayerMusicWaapiImporter.PatchMusicTrackStateVolumesInDocument(doc, "Music.wwu", patches);
        LayerMusicWaapiImporter.VerifyMusicTrackStateVolumesInDocument(doc, "Music.wwu", patches);

        var t1 = (XmlElement)doc.SelectSingleNode("//MusicTrack[@ID='{TRK-1}']")!;
        var t2 = (XmlElement)doc.SelectSingleNode("//MusicTrack[@ID='{TRK-2}']")!;
        var t3 = (XmlElement)doc.SelectSingleNode("//MusicTrack[@ID='{TRK-3}']")!;

        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t1, "A"));
        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t1, "B"));
        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t1, "C"));

        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t2, "A"));
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t2, "B"));
        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t2, "C"));

        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t3, "A"));
        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t3, "B"));
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t3, "C"));
    }

    [Fact]
    public void PatchMusicTrackStateVolumes_AdditiveMode_UnmutesCumulatively()
    {
        var doc = CreateThreeTrackMusicWwu();
        var stateIds = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["A"] = "{ST-A}",
            ["B"] = "{ST-B}",
            ["C"] = "{ST-C}",
        };
        var ordered = new[] { "A", "B", "C" };
        var patches = new[]
        {
            MakeVolumePatch("{TRK-1}", "bgm_a", stateIds, ordered, "A", additive: true),
            MakeVolumePatch("{TRK-2}", "bgm_b", stateIds, ordered, "B", additive: true),
            MakeVolumePatch("{TRK-3}", "bgm_c", stateIds, ordered, "C", additive: true),
        };

        LayerMusicWaapiImporter.PatchMusicTrackStateVolumesInDocument(doc, "Music.wwu", patches);
        LayerMusicWaapiImporter.VerifyMusicTrackStateVolumesInDocument(doc, "Music.wwu", patches);

        var t1 = (XmlElement)doc.SelectSingleNode("//MusicTrack[@ID='{TRK-1}']")!;
        var t2 = (XmlElement)doc.SelectSingleNode("//MusicTrack[@ID='{TRK-2}']")!;
        var t3 = (XmlElement)doc.SelectSingleNode("//MusicTrack[@ID='{TRK-3}']")!;

        // レーン 1 (A): A/B/C すべて 0 dB
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t1, "A"));
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t1, "B"));
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t1, "C"));

        // レーン 2 (B): A=-108 dB、B/C=0 dB
        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t2, "A"));
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t2, "B"));
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t2, "C"));

        // レーン 3 (C): A/B=-108 dB、C=0 dB
        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t3, "A"));
        Assert.Equal(-108.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t3, "B"));
        Assert.Equal(0.0, LayerMusicWaapiImporter.ReadCustomStateVolume(t3, "C"));
    }

    [Fact]
    public void PatchPlayAtAndPostExit_WritesAndVerifies()
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml("""
            <WwiseDocument>
              <InteractiveMusic>
                <WorkUnit Name="Default Work Unit">
                  <ChildrenList>
                    <MusicPlaylistContainer Name="bgm_a" ID="{PLC-1}">
                      <ReferenceList>
                        <Reference Name="TransitionRoot">
                          <Custom>
                            <MusicTransition Name="" ID="{TR-ROOT}">
                              <PropertyList>
                                <Property Name="IsFolder" Type="bool" Value="True" />
                              </PropertyList>
                              <ChildrenList>
                                <MusicTransition Name="Transition" ID="{TR-ANY}">
                                  <PropertyList />
                                </MusicTransition>
                              </ChildrenList>
                            </MusicTransition>
                          </Custom>
                        </Reference>
                      </ReferenceList>
                      <ChildrenList>
                        <MusicSegment Name="bgm_a_b" ID="{SEG-1}">
                          <ChildrenList>
                            <MusicTrack Name="bgm_a" ID="{TRK-1}">
                              <ObjectLists>
                                <ObjectList Name="Sequences">
                                  <Reference>
                                    <Local>
                                      <MusicTrackSequence Name="" ID="{SEQ-1}">
                                        <ObjectLists>
                                          <ObjectList Name="Clips">
                                            <Reference>
                                              <Local>
                                                <MusicClip Name="bgm_a" ID="{CLIP-1}" />
                                              </Local>
                                            </Reference>
                                          </ObjectList>
                                        </ObjectLists>
                                      </MusicTrackSequence>
                                    </Local>
                                  </Reference>
                                </ObjectList>
                              </ObjectLists>
                            </MusicTrack>
                          </ChildrenList>
                        </MusicSegment>
                      </ChildrenList>
                    </MusicPlaylistContainer>
                  </ChildrenList>
                </WorkUnit>
              </InteractiveMusic>
            </WwiseDocument>
            """);

        LayerMusicWaapiImporter.PatchMusicClipPlayAtInDocument(
            doc,
            "Music.wwu",
            [new LayerMusicWaapiImporter.MusicClipPlayAtFix("{CLIP-1}", -4166.667)]);
        LayerMusicWaapiImporter.PatchPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_a", playPostExit: true);
        LayerMusicWaapiImporter.VerifyPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_a", expected: true);

        var playAtProp = doc.SelectSingleNode("//MusicClip[@ID='{CLIP-1}']/PropertyList/Property[@Name='PlayAt']") as XmlElement;
        Assert.NotNull(playAtProp);
        Assert.Equal("-4166.667", playAtProp!.GetAttribute("Value"));

        // Play -E オフ時は既存の True を False で上書きし、Exit Cue 以降を再生しない設定に戻す。
        LayerMusicWaapiImporter.PatchPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_a", playPostExit: false);
        LayerMusicWaapiImporter.VerifyPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_a", expected: false);
        var postExitProp = doc.SelectSingleNode(
            "//MusicPlaylistContainer[@Name='bgm_a']//MusicTransition[@ID='{TR-ANY}']/PropertyList/Property[@Name='PlaySourcePostExit']") as XmlElement;
        Assert.NotNull(postExitProp);
        Assert.Equal("False", postExitProp!.GetAttribute("Value"));
    }

    private static XmlDocument CreateThreeTrackMusicWwu()
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml("""
            <WwiseDocument>
              <InteractiveMusic>
                <WorkUnit Name="Default Work Unit">
                  <ChildrenList>
                    <MusicSegment Name="bgm_a" ID="{SEG-1}">
                      <ChildrenList>
                        <MusicTrack Name="bgm_a" ID="{TRK-1}"><ObjectLists /></MusicTrack>
                        <MusicTrack Name="bgm_b" ID="{TRK-2}"><ObjectLists /></MusicTrack>
                        <MusicTrack Name="bgm_c" ID="{TRK-3}"><ObjectLists /></MusicTrack>
                      </ChildrenList>
                    </MusicSegment>
                  </ChildrenList>
                </WorkUnit>
              </InteractiveMusic>
            </WwiseDocument>
            """);
        return doc;
    }

    private static LayerMusicWaapiImporter.MusicTrackStateVolumePatch MakeVolumePatch(
        string trackId,
        string trackName,
        IReadOnlyDictionary<string, string> stateIds,
        IReadOnlyList<string> ordered,
        string activeState,
        bool additive) =>
        new(
            WwuPath: "Music.wwu",
            TrackId: trackId,
            TrackName: trackName,
            StateGroupName: "bgm_a",
            StateGroupId: "{SG-1}",
            StateIdsByName: stateIds,
            OrderedStateNames: ordered,
            LayerStateName: activeState,
            AdditiveLayers: additive,
            MuteVolumeDb: LayerMusicWaapiImporter.GroupStateMuteVolumeDb,
            MusicSyncType: LayerMusicWaapiImporter.MusicSyncTypeImmediate);

    private static AudioDocument MakeDocument(int frames, string path)
    {
        var samples = new float[frames * 2];
        return new AudioDocument(samples, 48000, 2, 16, AudioFileKind.Wave, path);
    }
}

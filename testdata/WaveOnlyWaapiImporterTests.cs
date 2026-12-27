using System.Xml;
using MgaSonicAnvil.Wwise;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class WaveOnlyWaapiImporterTests
{
    [Fact]
    public void PatchPlaylistPostExit_WritesTrueAndFalseExplicitly()
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml("""
            <WwiseDocument>
              <InteractiveMusic>
                <WorkUnit Name="Default Work Unit">
                  <ChildrenList>
                    <MusicPlaylistContainer Name="bgm_main" ID="{PLC-1}">
                      <ReferenceList>
                        <Reference Name="TransitionRoot">
                          <Custom>
                            <MusicTransition Name="" ID="{TR-ROOT}">
                              <PropertyList>
                                <Property Name="IsFolder" Type="bool" Value="True" />
                              </PropertyList>
                              <ChildrenList>
                                <MusicTransition Name="Transition" ID="{TR-ANY}">
                                  <PropertyList>
                                    <Property Name="PlaySourcePostExit" Type="bool" Value="True" />
                                  </PropertyList>
                                </MusicTransition>
                              </ChildrenList>
                            </MusicTransition>
                          </Custom>
                        </Reference>
                      </ReferenceList>
                    </MusicPlaylistContainer>
                  </ChildrenList>
                </WorkUnit>
              </InteractiveMusic>
            </WwiseDocument>
            """);

        // Play -E オフ時は既定・前回の True を明示的に False で上書きする。
        WaveOnlyWaapiImporter.PatchPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_main", playPostExit: false);
        WaveOnlyWaapiImporter.VerifyPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_main", expected: false);
        var prop = doc.SelectSingleNode(
            "//MusicPlaylistContainer[@Name='bgm_main']//MusicTransition[@ID='{TR-ANY}']/PropertyList/Property[@Name='PlaySourcePostExit']") as XmlElement;
        Assert.NotNull(prop);
        Assert.Equal("False", prop!.GetAttribute("Value"));

        // Play -E オン時は True へ切り替わる。
        WaveOnlyWaapiImporter.PatchPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_main", playPostExit: true);
        WaveOnlyWaapiImporter.VerifyPlaylistPostExitInDocument(doc, "Music.wwu", "bgm_main", expected: true);
        Assert.Equal("True", prop.GetAttribute("Value"));
    }
}

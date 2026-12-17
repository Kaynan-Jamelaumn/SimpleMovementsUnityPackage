#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Text;
using NUnit.Framework;

namespace SimpleMovements.Setup.Tests
{
    /// <summary>Reading object format versions from text-serialized assets (what Re-save Old Mesh Assets looks for).</summary>
    public class SerializedAssetVersionsTests
    {
        private const string Header = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n";

        private static string Mesh(long fileId, int version) =>
            "--- !u!43 &" + fileId + "\nMesh:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_Name: ring\n" +
            "  serializedVersion: " + version + "\n  m_SubMeshes:\n  - serializedVersion: 2\n    firstByte: 0\n    indexCount: 6\n" +
            "  m_Shapes:\n    vertices: []\n    channels:\n    - serializedVersion: 1\n  m_VertexData:\n    serializedVersion: 3\n    m_VertexCount: 4\n";

        private const string Material =
            "--- !u!21 &2100000\nMaterial:\n  serializedVersion: 6\n  m_ObjectHideFlags: 0\n  m_Name: glow\n";

        [Test]
        public void AnOldMesh_ReportsItsOwnVersion_NotTheNestedOnes()
        {
            Assert.AreEqual(9, SerializedAssetVersions.OldestVersion(Header + Mesh(4300000, 9), SerializedAssetVersions.MeshClassId));
            Assert.AreEqual(11, SerializedAssetVersions.OldestVersion(Header + Mesh(4300000, 11), SerializedAssetVersions.MeshClassId));
        }

        [Test]
        public void SeveralMeshes_ReportTheOldest_AndOtherClassesAreIgnored()
        {
            string yaml = Header + Material + Mesh(4300000, 11) + Material.Replace("2100000", "2100002") + Mesh(4300002, 9);
            Assert.AreEqual(9, SerializedAssetVersions.OldestVersion(yaml, SerializedAssetVersions.MeshClassId));
            Assert.AreEqual(6, SerializedAssetVersions.OldestVersion(yaml, 21));
        }

        [Test]
        public void NoMesh_OrAnotherClassWhoseIdStartsTheSame_IsNotAMesh()
        {
            Assert.AreEqual(-1, SerializedAssetVersions.OldestVersion(Header + Material, SerializedAssetVersions.MeshClassId));
            Assert.AreEqual(-1, SerializedAssetVersions.OldestVersion(Header + Mesh(4300000, 9).Replace("!u!43 &", "!u!430 &"), SerializedAssetVersions.MeshClassId));
            Assert.AreEqual(-1, SerializedAssetVersions.OldestVersion("", SerializedAssetVersions.MeshClassId));
            Assert.AreEqual(-1, SerializedAssetVersions.OldestVersion(null, SerializedAssetVersions.MeshClassId));
        }

        [Test]
        public void AMeshWithoutAVersionField_IsSkipped_WithoutReadingTheNextObjectsVersion()
        {
            string noVersion = "--- !u!43 &4300000\nMesh:\n  m_Name: odd\n  m_SubMeshes: []\n";
            Assert.AreEqual(-1, SerializedAssetVersions.OldestVersion(Header + noVersion + Material, SerializedAssetVersions.MeshClassId));
            Assert.AreEqual(9, SerializedAssetVersions.OldestVersion(Header + noVersion + Mesh(4300002, 9), SerializedAssetVersions.MeshClassId));
        }

        [Test]
        public void WindowsLineEndings_ReadTheSame()
        {
            string yaml = (Header + Mesh(4300000, 11) + Mesh(4300002, 9)).Replace("\n", "\r\n");
            Assert.AreEqual(9, SerializedAssetVersions.OldestVersion(yaml, SerializedAssetVersions.MeshClassId));
        }

        [Test]
        public void OnlyFilesStartingWithTheYamlMarker_AreText()
        {
            byte[] text = Encoding.ASCII.GetBytes("%YAML 1.1");
            Assert.IsTrue(SerializedAssetVersions.IsText(text, 5));
            Assert.IsFalse(SerializedAssetVersions.IsText(text, 4));
            Assert.IsFalse(SerializedAssetVersions.IsText(new byte[] { 0, 0, 0, 0, 0x16 }, 5));
        }
    }
}
#endif

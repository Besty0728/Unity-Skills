using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class WorkflowBookmarkTests
    {
        [Test]
        public void BookmarkSet_ThenBookmarkList_ReturnsCreatedBookmark()
        {
            string name = "BookmarkTest_" + System.Guid.NewGuid().ToString("N");
            try
            {
                var setJson = ToJObject(CameraSkills.ManageCamera("bookmark_set", bookmarkName: name, note: "bookmark note"));
                Assert.That(setJson["success"]?.Value<bool>(), Is.True);

                var listJson = ToJObject(CameraSkills.ManageCamera("bookmark_list"));
                Assert.That(listJson["success"]?.Value<bool>(), Is.True);
                Assert.That(listJson["count"]?.Value<int>(), Is.GreaterThanOrEqualTo(1));
                Assert.That(listJson["bookmarks"]?.ToString(), Does.Contain(name));

                var restored = ToJObject(CameraSkills.ManageCamera("bookmark_goto", bookmarkName: name));
                Assert.That(restored.Value<string>("note"), Is.EqualTo("bookmark note"));
            }
            finally
            {
                var deleteJson = ToJObject(CameraSkills.ManageCamera("bookmark_delete", bookmarkName: name));
                Assert.That(deleteJson["success"]?.Value<bool>(), Is.True);
            }
        }

        private static JObject ToJObject(object result)
        {
            return JObject.Parse(JsonConvert.SerializeObject(result));
        }
    }
}

// Producer:Betsy

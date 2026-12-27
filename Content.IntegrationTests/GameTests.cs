using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamShared.Network.Messages;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests;
[TestFixture]
public sealed class GameTests : ContentIntegrationTest {

    /// <summary>
    /// Tests to make sure the IntegrationTest project does not runtime.
    /// </summary>
    [Test]
    public async Task NoRuntimesTest() {
        var (client, server) = await StartConnectedServerClientPair();
        await RunTicksSync(client, server, 1000);
        Assert.That(server.IsAlive);
        var manager = server.ResolveDependency<DreamManager>();
        if(manager.LastDMException is not null) {
            Assert.Fail($"Runtime occurred on server boot: {manager.LastDMException}");
        }

        // What a page sends with a byond:// link. The test project's client/Topic() names the mob after it.
        await client.WaitPost(() => IoCManager.Resolve<IClientNetManager>().ClientSendMessage(new MsgTopic {
            Query = "?topic_test=C%2B%2B+%26+50%2525%3B"
        }));
        await RunTicksSync(client, server, 10);
        await server.WaitAssertion(() =>
            Assert.That(manager.Connections.Single().Mob!.GetVariable("name"), Is.EqualTo(new DreamValue("C++ & 50%25;"))));
    }
}

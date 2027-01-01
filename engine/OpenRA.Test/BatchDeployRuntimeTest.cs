using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class GuardianGiRuntimeTest
	{
		Order[] BatchDeploy(Actor[] actors, bool queued = false)
		{
			var pairs = actors.SelectMany(a => a.TraitsImplementing<IIssueDeployOrder>()
				.Where(t => t.CanIssueDeployOrder(a, queued))
				.Select(t => new TraitPair<IIssueDeployOrder>(a, t))).ToArray();
			var orders = BatchDeployOrderPolicy.CreateOrders(pairs, queued);
			foreach (var order in orders)
				foreach (var resolver in order.Subject.TraitsImplementing<IResolveOrder>())
					resolver.ResolveOrder(order.Subject, order);
			return orders;
		}

		[TestCase(false, false)]
		[TestCase(false, true)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void BatchDeployFiveExistingAndFiveNewThenUndeployAll(bool differentTypes, bool queued)
		{
			var existing = Enumerable.Range(0, 5).Select(i => Create("ggi", new CPos(4 + i, 4))).ToArray();
			var added = Enumerable.Range(0, 5).Select(i => Create(differentTypes ? "ggi-alt" : "ggi", new CPos(4 + i, 6))).ToArray();
			Tick(1);
			BatchDeploy(existing);
			Tick(30);
			var all = existing.Concat(added).ToArray();
			var orders = BatchDeploy(all, queued);
			Assert.That(orders.Select(o => o.Subject), Is.EquivalentTo(added), "Already deployed units must receive no order.");
			Assert.That(orders.All(o => o.Queued == queued), Is.True);
			Tick(30);
			Assert.That(all.Select(a => a.Trait<GrantConditionOnDeploy>().DeployState), Is.All.EqualTo(DeployState.Deployed));
			Assert.That(BatchDeploy(all).Length, Is.EqualTo(10));
			Tick(30);
			Assert.That(all.Select(a => a.Trait<GrantConditionOnDeploy>().DeployState), Is.All.EqualTo(DeployState.Undeployed));
		}

		[Test]
		public void BatchDeployWaitsForOtherTypeDeploymentAnimation()
		{
			var first = Create("ggi", new CPos(4, 4));
			var second = Create("ggi-alt", new CPos(6, 4));
			Tick(1);
			BatchDeploy(new[] { first }); Tick(30);
			BatchDeploy(new[] { second });
			for (var i = 0; i < 10 && second.Trait<GrantConditionOnDeploy>().DeployState == DeployState.Undeployed; i++)
				Tick(1);
			Assert.That(second.Trait<GrantConditionOnDeploy>().DeployState, Is.EqualTo(DeployState.Deploying));
			Assert.That(BatchDeploy(new[] { first, second }), Is.Empty);
			Tick(30);
			Assert.That(first.Trait<GrantConditionOnDeploy>().DeployState, Is.EqualTo(DeployState.Deployed));
		}
	}
}

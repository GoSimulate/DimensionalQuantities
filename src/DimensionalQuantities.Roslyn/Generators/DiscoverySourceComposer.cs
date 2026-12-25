using System.Collections.Immutable;
using DimensionalQuantities.Roslyn.Discovery;

namespace DimensionalQuantities.Roslyn.Generators;

internal static class DiscoverySourceComposer
{
	public static ImmutableArray<GeneratedSource> ComposeDefaults(QuantityGenerationPlan plan, ExtensionNamespace extensionNamespace) =>
	[
		new("Quantities.g.cs", QuantitySourceEmitter.Emit([.. plan.KnownQuantities, .. plan.AdditionalQuantities], extensionNamespace)),
		new("DefaultPowers.g.cs", PowerSourceEmitter.Emit(plan, extensionNamespace, "DefaultPowerExtensions")),
		new("DefaultPowerMethods.g.cs", PowerMethodSourceEmitter.Emit(plan, extensionNamespace, "DefaultPowerMethodExtensions"))
	];

	public static ImmutableArray<GeneratedSource> Compose(QuantityGenerationPlan plan,
		ImmutableArray<EnglishExponentAlias> aliases, ExtensionNamespace extensionNamespace)
	{
		ImmutableArray<GeneratedSource>.Builder sources = ImmutableArray.CreateBuilder<GeneratedSource>();
		if (!aliases.IsEmpty)
		{
			sources.Add(new("EnglishExponents.g.cs", EnglishExponentAliasEmitter.Emit(aliases)));
		}

		if (!plan.AdditionalQuantities.IsEmpty)
		{
			sources.Add(new("DiscoveredQuantities.g.cs", QuantitySourceEmitter.Emit(plan.AdditionalQuantities, extensionNamespace)));
		}

		if (!plan.Operations.IsEmpty)
		{
			sources.Add(new("Arithmetic.g.cs", ArithmeticSourceEmitter.Emit(plan, extensionNamespace)));
		}

		if (!plan.PowerOperations.IsEmpty)
		{
			sources.Add(new("Powers.g.cs", PowerSourceEmitter.Emit(plan, extensionNamespace)));
		}

		if (!plan.PowerMethodOperations.IsEmpty)
		{
			sources.Add(new("PowerMethods.g.cs", PowerMethodSourceEmitter.Emit(plan, extensionNamespace)));
		}

		return sources.ToImmutable();
	}
}

namespace DimensionalQuantities.Units.Declarations;

/// <summary>Identifies a generated source of named units for a quantity in a referenced assembly.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class UnitAliasProviderAttribute : Attribute
{
	/// <summary>Associates a quantity with its generated conversion class.</summary>
	public UnitAliasProviderAttribute(Type quantityType, Type providerType)
	{
		QuantityType = quantityType;
		ProviderType = providerType;
	}

	/// <summary>The closed quantity type.</summary>
	public Type QuantityType { get; }

	/// <summary>The generated conversion class.</summary>
	public Type ProviderType { get; }
}

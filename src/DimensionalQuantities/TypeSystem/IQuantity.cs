namespace DimensionalQuantities.TypeSystem;

/// <summary>A quantity whose magnitude can be read in coherent SI base units.</summary>
public interface IQuantity
{
	/// <summary>Returns the magnitude in coherent SI base units for this quantity's dimension.</summary>
	double AsSiBaseUnit();
}

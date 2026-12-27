namespace Ged.Core.Assets;

/// <summary>What an <see cref="AssetVfs.Rescan"/> found compared with the previous read of the loose folders.</summary>
/// <param name="Added">Files that appeared.</param>
/// <param name="Removed">Files that are gone.</param>
public readonly record struct AssetRescanResult(int Added, int Removed);

using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;
using Darkraise.Games.SpaceRanger.ServiceModels;

namespace Darkraise.Games.SpaceRanger.Services;

/// <summary>
/// Main service for managing Space Rangers mods.
/// Provides functionality for scanning, comparing, and collecting mods.
/// </summary>
public interface ISpaceRangerService : IModScanner, IModComparator, IModExporter, IDatFileService { }

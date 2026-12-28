using System.Collections.Generic;
using System.Threading.Tasks;

namespace VoxelStarship.Core
{
    public interface IBlueprintRepository
    {
        Task SaveBlueprintAsync(ShipBlueprint blueprint);
        Task<ShipBlueprint> LoadBlueprintAsync(string blueprintId);
        Task<List<ShipBlueprint>> GetPlayerBlueprintsAsync();
        Task DeleteBlueprintAsync(string blueprintId);
        Task<List<ShipBlueprint>> GetEnemyFleetsAsync();
    }
}
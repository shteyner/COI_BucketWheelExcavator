using Mafi;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.PropertiesDb;
using Mafi.Core.Research;

namespace BucketWheelExcavator;

internal static class BweIds {
    public static readonly StaticEntityProto.ID Station = new("BucketWheelExcavator_Station");
    public static readonly StaticEntityProto.ID Substation = new("BucketWheelExcavator_Substation");
    public static readonly ProductProto.ID Parts = new("BucketWheelExcavator_Parts");
    public static readonly DynamicEntityProto.ID Excavator = new("BucketWheelExcavator_Excavator");
    public static readonly ResearchNodeProto.ID Research = new("BucketWheelExcavator_Research");
    public static readonly ResearchNodeProto.ID CablesResearch = new("BucketWheelExcavator_CablesResearch");
    /// <summary>How far the cables of all stations reach, against <see cref="BweStationProto.BaseReach"/>.</summary>
    public static readonly PropertyId<Percent> CableReach = new("BucketWheelExcavator_CableReach");
}

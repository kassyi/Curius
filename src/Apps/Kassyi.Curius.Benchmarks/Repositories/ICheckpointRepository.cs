using Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

namespace Kassyi.Curius.Benchmarks.Repositories;

public interface ICheckpointRepository
{
    bool Exists();
    FermatPrpCheckpoint Load();
    void Save(FermatPrpCheckpoint checkpoint);
}

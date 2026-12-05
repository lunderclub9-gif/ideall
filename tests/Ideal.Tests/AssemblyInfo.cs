using Xunit;

// The IPC tests bind a fixed pipe name and mutate IDEAL_DATA_DIR, both process-wide.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

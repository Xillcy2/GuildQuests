using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Tasks = System.Collections.Concurrent.ConcurrentDictionary<string, (string Id, string Title, string Objective, string Details)[]>;

// Optional cross-mod transport. Only BCL types cross assembly load contexts.
// Each publisher replaces its own immutable array. Worlds are weak keys, never saved.
internal static class QuestFeed
{
    const string Key = "Meitou.QuestLog.ActiveTasks.v1";
    static readonly ConditionalWeakTable<object, Tasks> Worlds = Shared();
    static ConditionalWeakTable<object, Tasks> Shared()
    {
        lock (AppDomain.CurrentDomain)
        {
            if (AppDomain.CurrentDomain.GetData(Key) is ConditionalWeakTable<object, Tasks> existing) return existing;
            var table = new ConditionalWeakTable<object, Tasks>();
            AppDomain.CurrentDomain.SetData(Key, table);
            return table;
        }
    }
    internal static Tasks For(object world) => Worlds.GetOrCreateValue(world);
}

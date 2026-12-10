// The two game layouts (MeitouMods/_dual/README.md): up to 0.17.1 the navigation is Meitou.Navigation.dll (namespace Meitou.Navigation); from
// 0.17.2-nightly.20261109 it is part of Meitou.Simulation.dll, namespace Meitou.Simulation.Navigation. A file keeps its classic using line
// (#if MEITOU_CLASSIC); the modern one is here, for every file. Record types: RecordTypes.cs.
#if MEITOU_MODERN
global using Meitou.Simulation.Navigation;
#endif

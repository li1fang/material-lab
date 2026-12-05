using UnityEngine;
public sealed class GroundSurfaceAssets
{
    readonly AssetBundle bundle;
    readonly string prefix;
    public GroundSurfaceAssets(AssetBundle bundle=null,string resourcePrefix=""){this.bundle=bundle;prefix=resourcePrefix;}
    public T Load<T>(string name) where T:Object =>
        bundle ? bundle.LoadAsset<T>(name) : Resources.Load<T>(prefix+name);
}

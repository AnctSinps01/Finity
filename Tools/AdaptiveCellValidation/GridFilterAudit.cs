using System;
using System.IO;
using UnityEngine;
using UnityEditor;
public static class GridFilterAudit
{
    public static void Run()
    {
        try
        {
            var kernel=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Editor/GridFilterAudit.compute");
            using(var buffer=new ComputeBuffer(9*128,16))
            {
                kernel.SetBuffer(0,"_Results",buffer);kernel.Dispatch(0,18,1,1);
                var data=new Vector4[9*128];buffer.GetData(data);
                double totalOld=0,totalNew=0;
                for(int c=0;c<9;c++)
                {
                    double oldError=0,newError=0,oldChange=0,newChange=0,maxError=0;
                    double refMean=0,refVariance=0,oldVariance=0,newVariance=0;
                    for(int p=0;p<128;p++)
                    {
                        var v=data[c*128+p];
                        if(float.IsNaN(v.z)||float.IsInfinity(v.z)||v.z<0||v.z>1)throw new Exception("Invalid filtered coverage");
                        oldError+=Math.Abs(v.x-v.y);newError+=Math.Abs(v.x-v.z);maxError=Math.Max(maxError,Math.Abs(v.x-v.z));
                        refMean+=v.x;
                        if(p>0){var prev=data[c*128+p-1];oldChange+=Math.Abs(v.y-prev.y);newChange+=Math.Abs(v.z-prev.z);}
                        refVariance+=v.x*v.x;oldVariance+=v.y*v.y;newVariance+=v.z*v.z;
                    }
                    totalOld+=oldError;totalNew+=newError;
                    if(newError>oldError+128*0.002)throw new Exception($"Filter regressed in footprint case {c}");
                    Debug.Log($"[GridFilterAudit] case={c} oldMAE={oldError/128:F6} newMAE={newError/128:F6} maxError={maxError:F6} referenceMean={refMean/128:F6} oldPhaseVariation={oldChange:F6} newPhaseVariation={newChange:F6}");
                }
                if(totalNew>=totalOld*0.5)throw new Exception("Directional filtering failed to halve aggregate reference error");
                File.WriteAllText("GridFilterAudit.json",JsonUtility.ToJson(new Results{values=data},true));
            }
            Debug.Log("[GridFilterAudit] OK");EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
    [Serializable]class Results{public Vector4[] values;}
}

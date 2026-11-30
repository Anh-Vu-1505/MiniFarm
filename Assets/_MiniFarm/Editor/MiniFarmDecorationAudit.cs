#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace MiniFarm.EditorTools
{
    public static class MiniFarmDecorationAudit
    {
        [MenuItem("Tools/MiniFarm/Checks/Kiem tra dat do tu do")]
        public static void RunMenu() { RunChecks(); }
        public static void RunBatch()
        {
            try { RunChecks(); EditorApplication.Exit(0); }
            catch(Exception ex) { Debug.LogError("DECOR_CHECKS_FAIL: "+ex); EditorApplication.Exit(1); }
        }
        private static void Check(bool ok,string reason,ref int n)
        { if(!ok)throw new InvalidOperationException(reason);n++; }
        private static void Reject(Action action,string reason,ref int n)
        {
            bool rejected=false;
            try {action();} catch(ArgumentException){rejected=true;}
            Check(rejected,reason,ref n);
        }
        private static MiniFarmExpansionSystem.ExpansionSave Fresh()
        {
            var s=new MiniFarmExpansionSystem.ExpansionSave();
            for(int i=0;i<s.extraCells.Length;i++)s.extraCells[i]=new MiniFarmExpansionSystem.ExtraCell();
            for(int i=0;i<s.animals.Length;i++)s.animals[i]=new MiniFarmExpansionSystem.AnimalState();
            return s;
        }
        private static void RunChecks()
        {
            int n=0;
            for(int k=0;k<MiniFarmDecorationVisual.Count;k++)
            {
                if(!MiniFarmDecorationVisual.IsPlaceable(k))continue;
                Check(MiniFarmDecorationVisual.FineOffset(k,0,0)==Vector2Int.zero,"Old origin "+k,ref n);
                for(int dx=-16;dx<=16;dx++)
                for(int dy=-16;dy<=16;dy++)
                {
                    Vector2Int old=MiniFarmDecorationVisual.LegacyGridOffset(k,dx,dy);
                    Check(MiniFarmDecorationVisual.FineOffset(k,old.x,old.y)==old,"Legacy offset compatibility "+k,ref n);
                }
                if(!MiniFarmDecorationVisual.IsFreeDecor(k))continue;
                Rect local=MiniFarmDecorationVisual.LocalContact(k);
                for(int i=-65;i<=65;i++)
                {
                    Vector3 mouse=new Vector3(i/32f,-i/32f,0);
                    MiniFarmDecorationVisual.CursorContact(mouse,local,out int x,out int y,out Vector2Int f);
                    Rect actual=MiniFarmDecorationVisual.Contact(k,x,y,f.x,f.y);
                    Check(Vector2.Distance(actual.center,(Vector2)mouse)<.023f,"Cursor follows contact "+k,ref n);
                }
            }
            var newDecor=new MiniFarmDecorationSystem.State();
            newDecor.placed.Add(new MiniFarmDecorationSystem.Placement{kind=0,x=0,y=0,fineX=-8});
            newDecor.placed.Add(new MiniFarmDecorationSystem.Placement{kind=4,x=0,y=0,fineX=8});
            MiniFarmDecorationSystem.ValidateJson(JsonUtility.ToJson(newDecor));n++;
            newDecor.placed[1].fineX=-8;
            Reject(()=>MiniFarmDecorationSystem.ValidateJson(JsonUtility.ToJson(newDecor)),"Same contact rejected",ref n);
            newDecor.placed[1].fineX=8;
            newDecor.placed.Add(new MiniFarmDecorationSystem.Placement{kind=6,x=0,y=0});
            MiniFarmDecorationSystem.ValidateJson(JsonUtility.ToJson(newDecor));n++;
            var oldGrid=new MiniFarmDecorationSystem.State();
            oldGrid.placed.Add(new MiniFarmDecorationSystem.Placement{kind=11,x=0,y=0});
            oldGrid.placed.Add(new MiniFarmDecorationSystem.Placement{kind=9,x=0,y=1});
            MiniFarmDecorationSystem.ValidateJson(JsonUtility.ToJson(oldGrid));n++;
            var legacy=Fresh();
            legacy.decorations.Add(new MiniFarmExpansionSystem.GardenDecor{kind=2,x=3,y=0,fineX=-8});
            legacy.decorations.Add(new MiniFarmExpansionSystem.GardenDecor{kind=4,x=3,y=0,fineX=8,fineY=4});
            legacy.gd11bJson=JsonUtility.ToJson(newDecor);
            MiniFarmExpansionSystem.ValidateImportSnapshotJson(JsonUtility.ToJson(legacy));n++;
            legacy.decorations[1].fineX=-8;
            Reject(()=>MiniFarmExpansionSystem.ValidateImportSnapshotJson(JsonUtility.ToJson(legacy)),"Legacy overlap rejected",ref n);
            Check(!MiniFarmDecorationVisual.ContactsOverlap(new Rect(0,0,1,1),new Rect(1,0,1,1)),"Edge touch allowed",ref n);
            Check(MiniFarmDecorationVisual.ContactsOverlap(new Rect(0,0,1,1),new Rect(.99f,0,1,1)),"True overlap rejected",ref n);
            Check(MiniFarmDecorationVisual.FineOffset(9,16,16)==Vector2Int.zero &&
                MiniFarmDecorationVisual.FineOffset(10,16,16)==Vector2Int.zero,"Hay unchanged",ref n);
            Check(MiniFarmExpansionSystem.LegacyDecorBodySize(0).x>MiniFarmExpansionSystem.LegacyDecorBodySize(0).y &&
                MiniFarmExpansionSystem.LegacyDecorBodySize(1).x<MiniFarmExpansionSystem.LegacyDecorBodySize(1).y,"Fence orientation",ref n);
            Debug.Log("DECOR_CHECKS_PASS: "+n+" pure placement/save checks. Play Mode still required.");
        }
    }
}
#endif

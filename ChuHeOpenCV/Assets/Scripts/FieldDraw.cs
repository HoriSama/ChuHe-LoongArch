using System;
using System.Collections.Generic;
using static System.Math;

namespace ChuHe
{
    // Piece and beacon counts apply to M. Lamp options are fixed when the first lamp is lit.
    [Serializable] public class FieldRules
    {
        public const int MaxPieces=32, MaxBeacons=9, MaxActivations=99;
        public bool kingA;
        public bool randomPieces=false, randomBeacons=false;
        public int pieces=18, minPieces=12, maxPieces=24;
        public int beacons=6, minBeacons=3, maxBeacons=9;
        // 0 preserves the original order/lastFirst/repeat options.
        public int activationCount=0;
        public bool lightAtStart=false;

        public FieldRules Copy()=>(FieldRules)MemberwiseClone();
        public static int Bound(int value,int limit)=>Max(1,Min(limit,value));
        static void BoundRange(ref int lo,ref int hi,int limit){
            int a=Bound(lo,limit),b=Bound(hi,limit);
            lo=Min(a,b);hi=Max(a,b);
        }
        public void Validate(){
            activationCount=Max(0,Min(MaxActivations,activationCount));
            pieces=Bound(pieces,MaxPieces);
            beacons=Bound(beacons,MaxBeacons);
            BoundRange(ref minPieces,ref maxPieces,MaxPieces);
            BoundRange(ref minBeacons,ref maxBeacons,MaxBeacons);
        }
    }

    public partial class Trial
    {
        // Keep the last draw separate from editable settings. Editing F3 never
        // changes a running trial. N can reuse its pads even after an edit.
        int[] drawnPads;
        int drawnPieces, presetSeed;
        bool drawnNorth;
        public bool RandomField=>drawnPads!=null;

        public void RestoreField(){
            if(!RandomField){Reset(cfg.seed);return;}
            drawnPads=null;special=false;
            Reset(presetSeed);
        }

        static int[] Candidates(Random rnd){
            var cells=new int[90];
            for(int j=0;j<cells.Length;j++)cells[j]=j;
            Shuffle(cells,rnd);return cells;
        }
        // Optional scenario suite. The navigator never receives this selection.
        bool special;
        public bool KingA=>RandomField&&special;
        public int MapNumber {get;private set;}
        public string MapId=>(KingA?"A":"")+(RandomField?MapNumber:cfg.seed).ToString()+
            (RandomField&&cfg.seed!=MapNumber?"*":"");
        int drawKing,openSide;
        readonly List<int> guards=new List<int>();
        void SelectKing(int seed,bool numbered){
            string mode=numbered?null:Environment.GetEnvironmentVariable("CHUHE_KING");
            if(string.IsNullOrEmpty(mode)&&cfg.field.kingA)mode="cycle";
            int variant=0;
            if(mode=="cycle")variant=1+((seed%12)+12)%12;
            else int.TryParse(mode,out variant);
            special=variant>=1&&variant<=12;
            guards.Clear();
            if(special)drawnNorth=variant>6;
            int pattern=special?(variant-1)%6:-1;
            int inward=drawnNorth?-9:9;
            drawKing=(drawnNorth?85:4)+(pattern>=2?inward:0);
            if(!special)return;
            openSide=(seed&1)==0?1:-1;
            if(pattern==2)return;
            int width=pattern==1||pattern==5?1:0;
            for(int dx=-width;dx<=width;dx++){
                guards.Add(drawKing+inward+dx);
                if(pattern>=4)guards.Add(drawKing-inward+dx);
            }
            drawnPieces=Math.Max(drawnPieces,guards.Count+1);
        }
        bool Reserved(int cell){
            if(special){
                int offset=(cell-drawKing)*openSide;
                return guards.Contains(cell)||offset>=-1&&offset<=4||
                    cell==10||cell==16||cell==drawKing+(drawnNorth?-9:9);
            }
            return cell==4||cell==85||cell==(drawnNorth?76:13)||Array.IndexOf(Starts,cell)>=0;
        }
        public void FullDraw(int? number=null){
            var rules=cfg.field;
            rules.Validate();
            int seed=number??unchecked(cfg.seed+1);
            MapNumber=seed;
            if(!RandomField)presetSeed=cfg.seed;
            if(number.HasValue)drawnNorth=false;
            else if(!RandomField)drawnNorth=TargetNorth;
            var sizes=new Random(seed^0x41d89ef);
            int np=sizes.Next(rules.minPieces,rules.maxPieces+1);
            int nb=sizes.Next(rules.minBeacons,rules.maxBeacons+1);
            drawnPieces=rules.randomPieces?np:rules.pieces;
            SelectKing(seed,number.HasValue);
            int n=rules.randomBeacons?nb:rules.beacons;
            // Each pad must have a path from the push lane that crosses
            // no other pad. This also gives a legal re-entry for a repeat.
            // Numbered maps use the same starting exclusions as a fresh launch.
            int[] previous=Pads;
            if(number.HasValue){
                previous=new int[cfg.count];
                Array.Copy(StandardPads,previous,cfg.count);
            }
            Pads=new int[n];
            for(int i=0;i<n;i++)Pads[i]=-1;
            blocked=new bool[90];
            blocked[drawKing]=true;
            foreach(int g in guards)blocked[g]=true;
            var rng=new Random(seed^0x53140f2);
            int at=0;
            foreach(int j in Candidates(rng)){
                if(Reserved(j))continue;
                if(at==0&&Array.IndexOf(previous,j)>=0)continue;
                Pads[at]=j;
                if(!Connected()){Pads[at]=-1;continue;}
                if(++at==n)break;
            }
            if(at!=n)throw new InvalidOperationException("No valid beacon layout.");
            drawnPads=Pads;
            Reset(seed);
        }
        List<int> DrawStones(Random rng){
            // A trial placement is accepted only if the free floor stays
            // connected and every pad still has a reachable neighbour.
            int target=drawKing;
            for(int attempt=0;attempt<16;attempt++){
                Array.Clear(blocked,0,blocked.Length);
                blocked[target]=true;
                var stones=new List<int>{target};
                foreach(int g in guards){blocked[g]=true;stones.Add(g);}
                foreach(int j in Candidates(rng)){
                    if(stones.Count==drawnPieces)return stones;
                    if(Reserved(j)||Pad(j))continue;
                    blocked[j]=true;
                    if(Connected())stones.Add(j);
                    else blocked[j]=false;
                }
                if(stones.Count==drawnPieces)return stones;
            }
            throw new InvalidOperationException("No connected layout for selected stone count.");
        }
    }
}

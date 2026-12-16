using System;
using System.IO;

namespace ChuHe {
    public sealed partial class LoongCamera {
        internal const int MapBytes=196;
        internal readonly bool checkMap=Environment.GetEnvironmentVariable("CHUHE_COMPARE_MAP")=="1";
        internal int mapFrames,mapSnapshots,mapChecks,mapDiffs,mapContacts,mapLaunches,mapHeld;
        void MapStats(){
            if(mapSnapshots>0)log?.Invoke($"MAP_STATS snapshots={mapSnapshots} frames={mapFrames} starts={mapLaunches} entries={mapContacts} checks={mapChecks} mismatches={mapDiffs} frozen={mapHeld}");
        }
    }
    public sealed partial class VisionPilot {
        VisionPilot mapTwin;
        void ClearMapVotes(){
            if(mapTwin==null)return;
            Array.Clear(mapTwin.observed,0,90);mapTwin.map.ResetVotes();mapTwin.zeroCount=0;
        }
        // Differential test only. Consume the same raw recognition results, never
        // the guest map. This instance has no route or motor output connection.
        void ReplayObservation(byte[] b,int n){
            var q=mapTwin??(mapTwin=new VisionPilot(cell));
            q.stage=stage;q.time=time;q.pose=pose;q.heading=heading;
            q.showNext=showNext;q.irPeak=irPeak;q.replaying=replaying;
            q.map.changes.Clear();
            if(n<0){
                q.LocalContact();
                if(q.stage==Phase.Push&&nav.ReachedExit(pose))q.stage=Phase.Exit;
                if(q.stage==Phase.Exit&&nav.ClearedExit(pose))q.stage=Phase.Done;
                return;
            }
            if(n==0){q.Mark(remoteStation,Feature.Empty);return;}
            for(int k=0;k<n;k++){
                int j=nodeIds[k],p=16+4*k;
                var kind=(Feature)b[p];
                if(kind==Feature.Beacon)q.AcceptBeacon(j,b[p+1]==1,(sbyte)b[p+2]);
                else if(kind!=Feature.Unknown)q.Mark(j,kind);
            }
        }
        void VerifyMap(){
            var q=mapTwin;var m=q.map;
            remote.mapChecks++;
            int j=-1;
            for(int i=0;i<90;i++){
                if(m.kind[i]!=map.kind[i]||m.ids[i]!=map.ids[i]||m.crossed[i]!=map.crossed[i]||
                    m.lastSeen[i]!=map.lastSeen[i]){j=i;break;}
            }
            if(j<0&&m.king==map.king&&m.known==map.known&&m.pads==map.pads&&m.red==map.red&&
               m.expected==map.expected&&m.nextDigit==map.nextDigit&&q.accepted==accepted&&
               q.visited==visited&&q.stage==stage&&q.readNode==readNode&&q.readAt==readAt&&
               q.readDigit==readDigit&&q.nav.darkEntries==nav.darkEntries&&q.nav.DarkUsed==nav.DarkUsed)return;
            if(remote.mapDiffs++==0)remote.log?.Invoke($"MAP_DIFF time={time} node={j} known={map.known}/{m.known} expected={map.expected}/{m.expected} next={map.nextDigit}/{m.nextDigit} red={map.red}/{m.red} phase={stage}/{q.stage} read={readNode}/{q.readNode} dark={nav.darkEntries}/{q.nav.darkEntries}");
        }
        // During a hold the navigation mirror is deliberately not refreshed.
        // Verify the estimator's own persistent board has also stayed frozen.
        void VerifyFrozenMap(byte[] b){
            const int p=152;
            remote.mapHeld++;
            for(int i=0;i<90;i++){
                int f=b[p+16+i];
                if((f&7)!=(int)map.kind[i]||((f&8)!=0)!=map.crossed[i]||b[p+106+i]!=map.ids[i])
                    throw new IOException("guest map changed during localization hold");
            }
            if(b[p]!=map.known||b[p+1]!=map.pads||b[p+2]!=(byte)map.king||
               b[p+3]!=(byte)map.red||b[p+4]!=(byte)map.nextDigit||b[p+5]!=(byte)map.expected||
               b[p+6]!=visited||b[p+7]!=accepted)throw new IOException("guest mission changed during localization hold");
        }
        // n < 0 motion, 0 station commit, > 0 number of classified patches.
        // Only publish complete CRC-checked snapshots. Navigation reads this mirror.
        void ReceiveMap(byte[] b,int p,int n){
            if(remote.checkMap)ReplayObservation(b,n);
            int Field(int i)=>b[p+i]==255?-1:b[p+i];
            int king=Field(2),red=Field(3),next=Field(4),expected=Field(5);
            int phase=Field(8),contact=Field(9),entry=Field(10),read=Field(11),digit=Field(12);
            int end=Field(13),inferred=Field(14);
            if(b[p+15]!=1||king>=90||red>=90||next>9||expected>9||phase<0||phase>4||
               contact<0||contact>2||entry>=90||(contact>0&&entry<0)||read>=90||digit>9||
               (read>=0&&digit<0)||end>=90||inferred>=90)
                throw new IOException("invalid guest map header");
            int known=0,pads=0,crossed=0,used=0;
            for(int j=0;j<90;j++){
                int f=b[p+16+j],kind=f&7,id=b[p+106+j];
                if(f>=64||kind>4||id>9||(id>0&&((used&(1<<id))!=0||kind!=4))||
                    (kind!=4&&(f&40)!=0)||(j==king&&kind!=3)||(j==red&&kind!=4))
                    throw new IOException("invalid guest map node");
                used|=1<<id;
                if(kind!=0)known++;
                if(kind==4)pads++;
                if((f&8)!=0)crossed++;
            }
            if(known!=Field(0)||pads!=Field(1)||crossed!=Field(6)||known<map.known||Field(7)<accepted)
                throw new IOException("guest map counters");
            remote.mapSnapshots++;
            if(n==0)remote.mapLaunches++;
            if(n>0)remote.mapFrames++;
            for(int j=0;j<90;j++){
                int f=b[p+16+j],id=b[p+106+j];
                var kind=(Feature)(f&7);
                if(kind!=map.kind[j]){
                    if(map.kind[j]==Feature.Unknown)map.surface.RevealNode(map.points[j],cell);
                    map.kind[j]=kind;
                    if(map.changes.Count<256)map.changes.Add(j+"="+kind);
                }
                if(n>=0&&(f&16)!=0){
                    map.visible[j]=true;map.lastSeen[j]=time;map.pulse[j]=(f&32)!=0;
                }
                if(id!=map.ids[j]){
                    map.ids[j]=id;
                    if(id!=0)map.changes.Add(j+(inferred==j?"=inferred":"=id")+id);
                }
                if((f&8)!=0&&!map.crossed[j])map.changes.Add(j+"=crossed");
                map.crossed[j]=(f&8)!=0;
            }
            if(red>=0&&red!=map.red)map.changes.Add(red+"=red");
            if(next>=0&&next!=map.nextDigit)map.changes.Add(red+"=next"+next);
            if(end>=0)map.changes.Add(end+"=end");
            map.known=known;map.pads=pads;map.king=king;map.red=red;
            map.expected=expected;map.nextDigit=next;visited=crossed;accepted=Field(7);
            stage=(Phase)phase;
            if(read>=0){readNode=read;readDigit=digit;readAt=time;}
            if(contact!=0){
                remote.mapContacts++;
                nav.Contact(contact==2);planReference?.Contact(contact==2);
                if(contact==1)map.changes.Add(entry+"=dark");
            }
            if(remote.checkMap)VerifyMap();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using NeonDeck;
class LayoutTests {
 static Tuple<int,int> Span(int left,int right){return Tuple.Create(left,right);}
 static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
 static void Main(){
  Check(TaskbarLayout.FreeGaps(1920,new Tuple<int,int>[0],8).Count==0,"Unknown shell layout must not cover taskbar controls");
  var normal=TaskbarLayout.FreeGaps(1920,new[]{Span(0,580),Span(1720,1920)},8);
  Check(normal.Count==1&&normal[0].Item1==580&&normal[0].Item2==1720,"Normal left-aligned taskbar");
  Check(TaskbarLayout.SelectGap(normal,235)!=null,"Normal gap accepts player");
  var crowded=TaskbarLayout.FreeGaps(800,new[]{Span(0,650),Span(690,800)},8);
  Check(TaskbarLayout.SelectGap(crowded,235)==null,"Crowded taskbar must use fallback");
  var merged=TaskbarLayout.FreeGaps(800,new[]{Span(-20,200),Span(150,300),Span(250,400),Span(700,850)},8);
  Check(merged.Count==1&&merged[0].Item1==400&&merged[0].Item2==700,"Merge overlapping controls and clip screen edges");
  Check(TaskbarLayout.SelectGap(new[]{Span(0,234)},235)==null&&TaskbarLayout.SelectGap(new[]{Span(0,235)},235)!=null,"Minimum width boundary");
  var random=new Random(1234);
  for(int n=0;n<1000;n++){
   int width=random.Next(300,5000);var spans=new List<Tuple<int,int>>();
   for(int i=0;i<20;i++){int x=random.Next(-100,width+100);spans.Add(Span(x,x+random.Next(1,400)));}
   foreach(var gap in TaskbarLayout.FreeGaps(width,spans,8)){
    Check(gap.Item1>=8&&gap.Item2<=width-8&&gap.Item2>gap.Item1,"Gap must remain inside taskbar");
    Check(spans.All(x=>gap.Item2<=x.Item1||gap.Item1>=x.Item2),"Player gap overlaps an occupied control");
   }
  }
  Console.WriteLine("Passed: 6 layout cases and 1,000 randomized overlap checks.");
 }
}

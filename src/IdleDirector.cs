using System;
using System.Collections.Generic;

namespace NuonotaPet;

internal sealed class IdleDirector
{
    // Draw without replacement. Separate the larger turns by at least two small
    // gestures, including across the end of a deck.
    static readonly string[] small={"listen","sigh","drift","happy","jump","gather","glide"};
    static readonly string[] big={"turn","orbit"};
    readonly List<string> remaining=new();
    bool gentle;
    int sinceTurn;
    internal int Count{get;private set;}
    internal string Last{get;private set;}="";
    internal static double Duration(string name)=>name switch
    {
        "listen"=>4.4,"sigh"=>5.8,"drift"=>4.7,"happy"=>3.0,"jump"=>3.35,
        "gather"=>4.95,"glide"=>4.6,"turn"=>4.5,"orbit"=>5.3,
        _=>throw new ArgumentOutOfRangeException(nameof(name))
    };
    internal string Draw(Random rng,bool quiet)
    {
        if(quiet!=gentle){remaining.Clear();gentle=quiet;}
        if(remaining.Count==0)
        {
            remaining.AddRange(small);
            if(!quiet)remaining.AddRange(big);
            if(Count==0)sinceTurn=0;
        }
        // Leave quiet poses in reserve for the gap between the two long turns.
        bool Large(string s)=>s=="turn"||s=="orbit";
        int large=remaining.FindAll(Large).Count,smallCount=remaining.Count-large;
        bool oweTurn=large>0&&sinceTurn>=2&&(smallCount<=2*(large-1)||sinceTurn>=5);
        var choices=remaining.FindAll(s=>s!=Last&&(Large(s)?sinceTurn>=2:!oweTurn));
        if(choices.Count==0)choices=remaining.FindAll(s=>s!=Last);
        if(choices.Count==0)choices=remaining;
        Last=choices[rng.Next(choices.Count)];
        remaining.Remove(Last);
        Count++;
        sinceTurn=Large(Last)?0:sinceTurn+1;
        return Last;
    }
}

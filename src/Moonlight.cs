using System;
using System.Numerics;

namespace NuonotaPet;

internal sealed partial class SpiritPose
{
    void Quad(int i)
    {
        Indices[IndexCount++]=i; Indices[IndexCount++]=i+1;Indices[IndexCount++]=i+2;
        Indices[IndexCount++]=i+2;Indices[IndexCount++]=i+1;Indices[IndexCount++]=i+3;
    }
    void Spark(Vector3 center,float radius,float opacity,float rays,float cool)
    {
        if(opacity<.015f)return;
        var info=new Vector4(4,opacity,rays,cool);
        int k=VertexCount;
        for(int j=0;j<4;j++)
        {
            float u=(j&1)==0?-1:1,v=(j&2)==0?-1:1;
            Vertices[VertexCount++]=new(center+new Vector3(u*radius,0,v*radius),-Vector3.UnitY,new(u,v),info);
        }
        Quad(k);
    }
    void AddMoonlight(float t)
    {
        var matrix=skin[1]*root;
        Vector3 Point(float a,float radius,float d)
        {
            Vector3 p=pivot[1]+new Vector3(MathF.Cos(a)*radius,d,MathF.Sin(a)*radius);
            return Vector3.Transform(p,matrix);
        }
        // Sweep on the crescent's own plane. Detached sparks use the same coordinates
        // with screen-facing quads, so a side view still has glints without a face-on ring.
        for(int arc=0;arc<4;arc++)
        {
            float speed=arc<2?.68f:-.416f;
            float head=(arc%2)*MathF.PI+(arc<2?.64f:1.94f)+speed*t;
            float r=arc<2?.252f:.264f;
            float length=arc==0?1.21f:arc==1?.84f:arc==2?.59f:.34f;
            const int steps=62;
            for(int k=0;k<=steps;k++)
            {
                float f=k/(float)steps;
                float a=head-(1-f)*length*MathF.Sign(speed);
                float wave=.005f*MathF.Sin(2*a-t*.45f);
                float d=.031f*MathF.Sin(a*2.3f+.12f*t)-.011f;
                float pulse=Ease((f-.28f)/.71f);
                float energy=.92f+.13f*MathF.Sin(1.49f*t+arc*3.4f);
                float width=(.0034f+.0078f*pulse)*(arc<2?1:.74f)*energy;
                float alpha=(arc<2?.96f:.70f)*Ease(f*2.4f)*Ease((1-f)*6)*energy;
                int j=VertexCount;
                for(int side=-1;side<=1;side+=2)
                {
                    var pos=Point(a,r+wave+side*width,d);
                    Vertices[VertexCount++]=new(pos,-Vector3.UnitY,new(side,f),new(3,alpha,0,arc<2?.09f:.58f));
                }
                if(k<steps)Quad(j);
            }
            if(arc<2)
                Spark(Point(head-.088f,r+.005f*MathF.Sin(2*head-.45f*t),-.018f),
                      .023f+.009f*MathF.Cos(2.6f*t+arc),.83f,.75f,.08f);
        }
        for(int i=0;i<15;i++)
        {
            float phase=MathF.Tau*i*.618034f;
            float a=phase+t*(.174f+(i%4)*.029f);
            float pulse=MathF.Pow(.5f+.5f*MathF.Cos(t*(1.72f+(i%5)*.21f)+phase*3),2.7f);
            float radius=.239f+(i%4)*.018f+.009f*MathF.Sin(t*.74f+phase);
            float z=.061f*MathF.Sin(t*.89f+phase)-.011f;
            Spark(Point(a,radius,z),(.011f+.022f*pulse)*(i%3==0?1.20f:.80f),
                  .065f+.91f*pulse,i%3==0?.88f:.16f,i%4==0?.82f:.1f);
        }
        // A pair of highlights slips down each band in its own arc length domain.
        // Sample neighbouring skinned sections to avoid jumping between vertices.
        int sections=stripCenters.Length/2;
        for(int s=0;s<2;s++)for(int i=0;i<6;i++)
        {
            float u=t*(.23f+.018f*i)+.435f*i+.21f*s;
            u-=MathF.Floor(u);
            float v=(.45f+.51f*u)*(sections-1);
            int k=(int)v,ix=s*sections+k;
            Vector3 p=Vector3.Lerp(stripCenters[ix],stripCenters[ix+1],v-k);
            p.Y-=.015f;
            p.X+=(i==0?.013f:.023f)*MathF.Sin(i*9.3f+u*3.6f+s);
            float energy=MathF.Pow(MathF.Sin(u*MathF.PI),2);
            Spark(p,i==0?.015f:.007f,(i==0?.96f:.63f)*energy,i==0?.50f:.08f,.19f);
        }
        // A few short-lived motes rise between the two light ribbons.
        for(int i=0;i<8;i++)
        {
            float phase=i*2.39996f;
            float u=t*(.161f+.018f*(i%4))+.618034f*i;
            u-=MathF.Floor(u);
            float k=MathF.Sin(u*MathF.PI);
            float x=(i%2==0?1:-1)*(.09f+.078f*MathF.Sin(phase+t*.51f))+.043f*MathF.Cos(phase+u*3);
            var pos=Vector3.Transform(new Vector3(x,.11f+.121f*MathF.Cos(phase),-.37f+u*.66f),root);
            Spark(pos,.008f+.010f*k*k,.57f*k*k,.18f,i%3==0?.86f:.19f);
        }
    }
}

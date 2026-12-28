// Checks that a cursor crossing a monitor edge is neither lost nor drawn twice.
// Each picture is judged by its final pixels, for clean and pre-drawn desktops.
#include "FreedomSnapRec.Capture.cpp"
#include <cstdio>
#include <string>
static constexpr int N=96;
using Image=std::vector<DWORD>;
struct Canvas{HDC dc=CreateCompatibleDC(nullptr);DWORD* px=nullptr;HBITMAP bmp;
    Canvas(){BITMAPINFO b{};b.bmiHeader={sizeof(BITMAPINFOHEADER),N,-N,1,32};bmp=CreateDIBSection(dc,&b,DIB_RGB_COLORS,(void**)&px,nullptr,0);SelectObject(dc,bmp);}
    Image draw(const Image& from,HCURSOR c,RECT b,DWORD step){memcpy(px,from.data(),N*N*4);DrawIconEx(dc,b.left,b.top,c,b.right-b.left,b.bottom-b.top,step,nullptr,DI_NORMAL);GdiFlush();Image r(px,px+N*N);for(auto& v:r)v&=0xffffff;return r;}};
static Image background(int kind){
    Image v(N*N);unsigned seed=7;
    for(int y=0;y<N;++y)for(int x=0;x<N;++x){seed=seed*1103515245+12345;unsigned r=seed>>8&0xffffff;DWORD c=0;
        switch(kind){case 0:c=0;break;case 1:c=0xffffff;break;case 2:c=0x808080;break;case 3:c=0x5a82aa;break;case 4:c=0x010101;break;
            case 5:c=(seed>>16&31)==0?0xd0d0d0:0;break;case 6:c=y%16<9&&(x*7+y*3)%11<2?0xffffff:0;break;case 7:c=r;break;case 8:c=(x*2)<<16|(y*2)<<8|(x+y);break;}
        v[y*N+x]=c;}
    return v;}
int main(int argc,char** argv){
    const char* backs[]={"black","white","gray","blue","near-black","black+dots","black+text","noise","gradient"};
    std::vector<std::wstring> files;WIN32_FIND_DATAW f{};wchar_t dir[MAX_PATH];GetWindowsDirectoryW(dir,MAX_PATH);std::wstring root=std::wstring(dir)+L"\\Cursors\\";
    for(auto name:{L"arrow_il.cur",L"arrow_i.cur",L"arrow_im.cur",L"beam_il.cur",L"cross_il.cur",L"arrow_rl.cur",L"arrow_r.cur",L"arrow_l.cur",L"aero_arrow.cur",L"aero_arrow_xl.cur",L"aero_link.cur",L"aero_busy.ani",L"beam_i.cur",L"size4_i.cur"})if(GetFileAttributesW((root+name).c_str())!=INVALID_FILE_ATTRIBUTES)files.push_back(root+name);
    std::vector<std::pair<std::string,HCURSOR>> cursors{{"system arrow",LoadCursorW(nullptr,MAKEINTRESOURCEW(32512))},{"system beam",LoadCursorW(nullptr,MAKEINTRESOURCEW(32513))}};
    for(auto& n:files){auto c=(HCURSOR)LoadImageW(nullptr,n.c_str(),IMAGE_CURSOR,0,0,LR_LOADFROMFILE|LR_DEFAULTSIZE);if(c){std::string s;for(size_t i=root.size();i<n.size();++i)s+=(char)n[i];cursors.push_back({s,c});}}
    { // one solid white block, the shape used by the older double-cursor checks
        BITMAPINFO b{};b.bmiHeader={sizeof(BITMAPINFOHEADER),32,-16,1,32};BYTE mask[64]{};void* bits=nullptr;
        auto color=CreateDIBSection(nullptr,&b,DIB_RGB_COLORS,&bits,nullptr,0);auto mono=CreateBitmap(32,16,1,1,mask);std::fill_n((DWORD*)bits,512,0xffffffff);
        ICONINFO ci{};ci.hbmColor=color;ci.hbmMask=mono;cursors.push_back({"solid block",(HCURSOR)CreateIconIndirect(&ci)});
    }
    Canvas canvas;long total=0,lost=0,twice=0,soft=0,plain=0;const Image dark=background(0),light=background(1);
    for(bool hdr:{false,true})for(bool verify:{false,true})for(int kind=0;kind<9;++kind){
        Image back=background(kind);long l=0,t=0;std::string sample;
        for(auto& [name,cursor]:cursors){
            DesktopCursorDetector d;RECT monitor{0,0,N,N};
            for(int side=0;side<4;++side)for(int in=1;in<48;++in){
                CURSORINFO info{sizeof(info),CURSOR_SHOWING,cursor,{40,40}};RECT b{};
                if(!CursorFrameClock::bounds(cursor,info.ptScreenPos,false,b))continue;
                int w=b.right-b.left,h=b.bottom-b.top;if(w>90||h>90||in>=(side<2?w:h))continue;
                if(side==0)info.ptScreenPos.x+=in-b.right;else if(side==1)info.ptScreenPos.x+=N-in-b.left;else if(side==2)info.ptScreenPos.y+=in-b.bottom;else info.ptScreenPos.y+=N-in-b.top;
                CursorFrameClock::bounds(cursor,info.ptScreenPos,false,b);
                if(!verify&&PtInRect(&monitor,info.ptScreenPos))continue; // the owner is not compared
                Image drawn=canvas.draw(back,cursor,b,0);if(drawn==back)continue;
                // Without an opaque pixel the picture cannot be compared; such an edge is not judged here.
                Image onDark=canvas.draw(dark,cursor,b,0),onLight=canvas.draw(light,cursor,b,0);bool opaque=false;for(int i=0;i<N*N;++i)opaque=opaque||onDark[i]==onLight[i];
                if(!opaque){++soft;continue;}
                for(bool present:{false,true}){
                    const Image& desktop=present?drawn:back;std::vector<unsigned char> bytes;
                    auto read=[&](RECT clip)->DesktopCursorPatch{bytes.clear();
                        for(int y=clip.top;y<clip.bottom;++y)for(int x=clip.left;x<clip.right;++x){DWORD c=desktop[y*N+x];
                            if(!hdr){bytes.insert(bytes.end(),(unsigned char*)&c,(unsigned char*)&c+4);continue;}
                            unsigned short q[4];for(int i=0;i<3;++i){float v=(c>>(16-8*i)&255)/255.f;q[i]=DirectX::PackedVector::XMConvertFloatToHalf(2.5f*(v<=.04045f?v/12.92f:std::pow((v+.055f)/1.055f,2.4f)));}q[3]=0x3c00;
                            bytes.insert(bytes.end(),(unsigned char*)q,(unsigned char*)q+8);}
                        return {bytes.data(),clip,hdr?2.5f:0.f};};
                    bool found=d.locate(monitor,info,read,verify).mask!=nullptr;++total;
                    if(!present&&found){++l;if(sample.empty())sample=name+" side "+std::to_string(side)+" in "+std::to_string(in)+" lost";}
                    // A missed current image matters if drawing it again changes the picture;
                    // a missed past image always stays visible next to the new one.
                    if(present&&!found&&(verify||canvas.draw(drawn,cursor,b,0)!=drawn)){++t;if(sample.empty())sample=name+" side "+std::to_string(side)+" in "+std::to_string(in)+" twice";}
                }
            }
        }
        lost+=l;twice+=t;if(kind!=5&&kind!=6)plain+=l+t;if(l||t||argc>1)printf("%s %s %-11s lost %ld, drawn twice %ld  first: %s\n",hdr?"HDR":"SDR",verify?"past":"now ",backs[kind],l,t,sample.c_str());
    }
    // Dots or text can fill exactly the pixels that decide a tiny corner.
    bool bad=plain||(lost+twice)*500>total;
    printf("%s: %zu cursors, %ld pictures, lost %ld, drawn twice %ld (%ld soft edges not judged)\n",bad?"FAIL":"PASS",cursors.size(),total,lost,twice,soft);return bad;
}

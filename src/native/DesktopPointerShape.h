#pragma once

// Desktop Duplication positions the top-left pixel of the supplied shape.
struct DesktopPointerShape {
    std::vector<unsigned char> bytes;
    DXGI_OUTDUPL_POINTER_SHAPE_INFO info{};

    void update(IDXGIOutputDuplication* output,UINT size){
        if(!output||!size)return;
        bytes.resize(size);
        UINT required=0;
        winrt::check_hresult(output->GetFramePointerShape(size,bytes.data(),&required,&info));
    }
    bool valid()const{
        if(bytes.empty()||!info.Width||!info.Height||!info.Pitch||info.Height>bytes.size()/info.Pitch)return false;
        if(info.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME)
            return info.Height%2==0&&(info.Width+7ull)/8<=info.Pitch;
        return (info.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR||info.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR)&&
            info.Width<=info.Pitch/4;
    }
    int height()const{return info.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME?info.Height/2:info.Height;}
    RECT bounds(POINT p)const{return {p.x,p.y,p.x+static_cast<LONG>(info.Width),p.y+height()};}
    void draw(unsigned char* pixels,const RECT& area,POINT p)const{
        draw(pixels,area,p,bytes.data());
    }
    void draw(unsigned char* pixels,const RECT& area,POINT p,const unsigned char* shapeBytes)const{
        auto shape=bounds(p);
        RECT clip{};
        if(!IntersectRect(&clip,&area,&shape))return;
        size_t stride=static_cast<size_t>(area.right-area.left)*4;
        for(LONG y=clip.top;y<clip.bottom;++y){
            auto row=shapeBytes+static_cast<size_t>(y-p.y)*info.Pitch;
            auto dest=pixels+static_cast<size_t>(y-area.top)*stride+static_cast<size_t>(clip.left-area.left)*4;
            for(LONG x=clip.left;x<clip.right;++x,dest+=4){
                UINT i=x-p.x;
                if(info.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME){
                    auto bit=0x80>>(i%8);
                    unsigned char a=row[i/8]&bit?255:0;
                    unsigned char b=row[static_cast<size_t>(height())*info.Pitch+i/8]&bit?255:0;
                    for(int c=0;c<3;++c)dest[c]=(dest[c]&a)^b;
                }else{
                    auto src=row+static_cast<size_t>(i)*4;
                    if(info.Type==DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR){
                        for(int c=0;c<3;++c)dest[c]=src[3]?dest[c]^src[c]:src[c];
                    }else{
                        UINT alpha=src[3];
                        for(int c=0;c<3;++c)dest[c]=static_cast<unsigned char>((src[c]*alpha+dest[c]*(255-alpha)+127)/255);
                    }
                }
            }
        }
    }
};

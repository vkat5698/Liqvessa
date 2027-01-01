#include <d3dcompiler.h>
#include <cstdio>
int main(){
 ID3DBlob *b=nullptr,*err=nullptr;
 HRESULT hr=D3DCompileFromFile(L"Prism.hlsl",nullptr,nullptr,"main","ps_4_0",0,0,&b,&err);
 if(err)puts((char*)err->GetBufferPointer());
 if(FAILED(hr))return 1;
 return FAILED(D3DWriteBlobToFile(b,L"Prism.cso",true));
}

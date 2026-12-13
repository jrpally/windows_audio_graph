#include <windows.h>
#include <initguid.h>
#include <mmdeviceapi.h>
#include <devicetopology.h>
#include <audiopolicy.h>
#include <audioclient.h>
#include <functiondiscoverykeys_devpkey.h>
#include <wrl/client.h>
#include <endpointvolume.h>
#include <winrt/Windows.Media.Audio.h>
#include <winrt/Windows.Media.Control.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <chrono>
#include <bit>
#include <mutex>
#include <propsys.h>
#include <propvarutil.h>
#include <wrl/implements.h>
#include <cstring>
#include <vector>
#include <iostream>
#include <string>
using Microsoft::WRL::ComPtr;
using std::wstring;
struct ComText {
    LPWSTR value{};
    ~ComText(){ CoTaskMemFree(value); }
    wstring str() const { return value ? value : L""; }
};
void row(std::initializer_list<wstring> fields){
    bool first=true;
    for(const auto& field:fields){
        if(!first) std::cout << '\t';
        first=false;
        int n=WideCharToMultiByte(CP_UTF8,0,field.data(),(int)field.size(),nullptr,0,nullptr,nullptr);
        std::string bytes(n,' ');
        WideCharToMultiByte(CP_UTF8,0,field.data(),(int)field.size(),bytes.data(),n,nullptr,nullptr);
        for(char c:bytes){
            if(c=='%') std::cout<<"%25";
            else if(c=='\t') std::cout<<"%09";
            else if(c=='\n') std::cout<<"%0A";
            else if(c=='\r') std::cout<<"%0D";
            else std::cout<<c;
        }
    }
    std::cout<<'\n';
}
bool ok(HRESULT hr,const wstring& operation,const wstring& id=L""){
    if(SUCCEEDED(hr)) return true;
    wchar_t error[16]; swprintf_s(error,L"0x%08X",(unsigned)hr);
    row({L"error",operation,id,error}); return false;
}
void sessions(IMMDevice* device,const wstring& endpoint){
    ComPtr<IAudioSessionManager2> manager;
    if(!ok(device->Activate(__uuidof(IAudioSessionManager2),CLSCTX_ALL,nullptr,(void**)manager.GetAddressOf()),L"Activate session manager",endpoint)) return;
    ComPtr<IAudioSessionEnumerator> list;
    int count{};
    if(!ok(manager->GetSessionEnumerator(&list),L"GetSessionEnumerator",endpoint) ||
       !ok(list->GetCount(&count),L"Session count",endpoint)) return;
    for(int i=0;i<count;i++){
        ComPtr<IAudioSessionControl> base; ComPtr<IAudioSessionControl2> session;
        if(!ok(list->GetSession(i,&base),L"GetSession",endpoint)||!ok(base.As(&session),L"IAudioSessionControl2",endpoint)) continue;
        ComText id; AudioSessionState state{}; DWORD pid{};
        if(!ok(session->GetSessionInstanceIdentifier(&id.value),L"Session instance ID",endpoint)) continue;
        auto pidResult=session->GetProcessId(&pid);
        auto stateResult=session->GetState(&state);
        wstring owner=ok(pidResult,L"GetProcessId",id.str())?std::to_wstring(pid):L"";
        wstring status=ok(stateResult,L"GetState",id.str())?(state==AudioSessionStateActive?L"Active":state==AudioSessionStateInactive?L"Inactive":L"Expired"):L"Unknown";
        row({L"session",endpoint,id.str(),owner,status,SUCCEEDED(pidResult) && pidResult!=S_OK?L"Initial process of shared session":L"Session process"});
    }
}
wstring propertyName(const PROPERTYKEY& key){
    ComText text;
    if(SUCCEEDED(PSGetNameFromPropertyKey(key,&text.value)))return text.str();
    wchar_t guid[40]{};
    StringFromGUID2(key.fmtid,guid,40);
    return wstring(guid)+L","+std::to_wstring(key.pid);
}

void specifications(IPropertyStore* props,const wstring& endpoint){
    DWORD count{};
    if(!props || !ok(props->GetCount(&count),L"Device properties",endpoint))return;
    for(DWORD i=0;i<count;++i){
        PROPERTYKEY key{};
        if(FAILED(props->GetAt(i,&key)))continue;
        auto name=propertyName(key);
        if(key==PKEY_Device_HardwareIds)name=L"Hardware IDs";
        else if(key==PKEY_Device_Manufacturer)name=L"Manufacturer";
        else if(key==PKEY_Device_DriverVersion)name=L"Driver version";
        else if(key==PKEY_Device_InstanceId)name=L"Instance ID";
        else if(key==PKEY_Device_ContainerId)name=L"Container ID";
        else if(key==PKEY_Device_ModelId)name=L"Model ID";
        else if(key==PKEY_Device_DeviceDesc)name=L"Description";
        else if(key==PKEY_AudioEndpoint_FormFactor)name=L"Form factor code";
        else if(key==PKEY_AudioEndpoint_PhysicalSpeakers)name=L"Speaker mask";
        else if(name.find(L"SKU")==wstring::npos && name.find(L"Sku")==wstring::npos &&
                name.find(L"Model")==wstring::npos && name.find(L"ProductName")==wstring::npos &&
                name.find(L"Manufacturer")==wstring::npos && name.find(L"DriverProvider")==wstring::npos)continue;
        PROPVARIANT value{};
        ComText text;
        if(SUCCEEDED(props->GetValue(key,&value)) && SUCCEEDED(PropVariantToStringAlloc(value,&text.value)) && !text.str().empty())
            row({L"spec",endpoint,name,text.str()});
        PropVariantClear(&value);
    }
}

void playingMedia(){
    using namespace winrt::Windows::Media::Control;
    try{
        auto request=GlobalSystemMediaTransportControlsSessionManager::RequestAsync();
        if(request.wait_for(std::chrono::milliseconds(500))!=winrt::Windows::Foundation::AsyncStatus::Completed){
            row({L"players",L"Media controls unavailable or timed out"});return;
        }
        auto manager=request.GetResults();
        for(auto const& session:manager.GetSessions()){
            auto info=session.GetPlaybackInfo();
            if(!info) continue;
            auto status=info.PlaybackStatus();
            bool playing=status==GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing;
            if(!playing && status!=GlobalSystemMediaTransportControlsSessionPlaybackStatus::Paused) continue;
            wstring app(session.SourceAppUserModelId().c_str());
            if(playing) row({L"player",app});
            if(app.find(L"Microsoft.ZuneMusic_")!=0 && app.find(L"Microsoft.Media.Player")!=0 &&
               app.find(L"Microsoft.ZuneVideo_")!=0 && _wcsicmp(app.c_str(),L"wmplayer.exe")!=0) continue;
            wstring title;
            try{
                auto properties=session.TryGetMediaPropertiesAsync();
                if(properties.wait_for(std::chrono::milliseconds(250))==winrt::Windows::Foundation::AsyncStatus::Completed){
                    auto metadata=properties.GetResults();
                    if(metadata) title=metadata.Title().c_str();
                }
            }catch(const winrt::hresult_error&){}
            row({L"mediaTitle",app,playing?L"Playing":L"Paused",title});
        }
        row({L"players",L"Windows media controls sampled"});
    }catch(const winrt::hresult_error& e){
        row({L"players",L"Media controls unavailable: "+wstring(e.message().c_str())});
    }
}
int collect(){
    ComPtr<IMMDeviceEnumerator> enumerator;
    if(!ok(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&enumerator)),L"Create endpoint enumerator")) return 1;
    for(auto flow:{eRender,eCapture}){
        ComPtr<IMMDeviceCollection> devices; UINT count{};
        if(!ok(enumerator->EnumAudioEndpoints(flow,DEVICE_STATEMASK_ALL,&devices),L"EnumAudioEndpoints") ||
           !ok(devices->GetCount(&count),L"Endpoint count")) continue;
        for(UINT i=0;i<count;i++){
            ComPtr<IMMDevice> device; ComText id; DWORD state{};
            if(!ok(devices->Item(i,&device),L"Endpoint item") || !ok(device->GetId(&id.value),L"Endpoint ID")) continue;
            ok(device->GetState(&state),L"Endpoint state",id.str());
            ComPtr<IPropertyStore> props; PROPVARIANT value{};
            wstring name=L"Unnamed endpoint";
            if(ok(device->OpenPropertyStore(STGM_READ,&props),L"Endpoint property store",id.str()) &&
               ok(props->GetValue(PKEY_Device_FriendlyName,&value),L"Endpoint name",id.str()) && value.vt==VT_LPWSTR && value.pwszVal) name=value.pwszVal;
            PropVariantClear(&value);
            specifications(props.Get(),id.str());
            PROPVARIANT setting{};
            HRESULT readFx=props?props->GetValue(PKEY_AudioEndpoint_Disable_SysFx,&setting):E_ACCESSDENIED;
            wchar_t reason[80]{};
            if(FAILED(readFx))swprintf_s(reason,L"unreadable (0x%08X)",static_cast<unsigned>(readFx));
            else if(setting.vt==VT_EMPTY)swprintf_s(reason,L"property absent");
            else if(setting.vt!=VT_UI4)swprintf_s(reason,L"unexpected type %u",static_cast<unsigned>(setting.vt));
            row({L"spec",id.str(),L"PKEY_AudioEndpoint_Disable_SysFx",
                SUCCEEDED(readFx)&&setting.vt==VT_UI4?std::to_wstring(setting.ulVal):wstring(reason)});
            PropVariantClear(&setting);
            ComPtr<IDeviceTopology> topology;
            UINT connectors{};
            if(SUCCEEDED(device->Activate(__uuidof(IDeviceTopology),CLSCTX_ALL,nullptr,(void**)topology.GetAddressOf())) &&
               SUCCEEDED(topology->GetConnectorCount(&connectors)))
                row({L"spec",id.str(),L"Topology connectors",std::to_wstring(connectors)});
            if(flow==eRender){
                ComPtr<IAudioClient2> client;
                BOOL capable=FALSE;
                HRESULT hr=device->Activate(__uuidof(IAudioClient2),CLSCTX_ALL,nullptr,(void**)client.GetAddressOf());
                if(SUCCEEDED(hr))hr=client->IsOffloadCapable(AudioCategory_Media,&capable);
                wchar_t error[32]{};
                swprintf_s(error,L"unknown (0x%08X)",static_cast<unsigned>(hr));
                row({L"offload",id.str(),FAILED(hr)?error:(capable?L"supported":L"not supported by this endpoint")});
            }
            row({L"endpoint",id.str(),name,flow==eRender?L"Render":L"Capture",std::to_wstring(state)});
            if(state==DEVICE_STATE_ACTIVE) sessions(device.Get(),id.str());
        }
    }
    playingMedia();
    return 0;
}
struct Route {
    wstring endpoint,name,direction,session,pid,state,association;
    ComPtr<IAudioMeterInformation> meter;
    HRESULT meterStatus{};
    unsigned channels{},mask{},rate{};
    wstring formatSource,spatial;
    std::vector<float> peaks;
};
void readFormat(Route& route,const WAVEFORMATEX& f){
    route.channels=f.nChannels;route.rate=f.nSamplesPerSec;
    if(f.wFormatTag==WAVE_FORMAT_EXTENSIBLE && f.cbSize>=sizeof(WAVEFORMATEXTENSIBLE)-sizeof(WAVEFORMATEX))
        route.mask=reinterpret_cast<const WAVEFORMATEXTENSIBLE*>(&f)->dwChannelMask;
}
void describeEndpoint(Route& route,IMMDevice* device,IPropertyStore* props){
    ComPtr<IAudioClient> client; WAVEFORMATEX* mix{};
    if(SUCCEEDED(device->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,(void**)client.GetAddressOf())) &&
        SUCCEEDED(client->GetMixFormat(&mix)) && mix){
        readFormat(route,*mix);route.formatSource=L"Shared mix";
    }
    CoTaskMemFree(mix);
    if(!route.channels && props){
        PROPVARIANT value{};
        if(SUCCEEDED(props->GetValue(PKEY_AudioEngine_DeviceFormat,&value)) && value.vt==VT_BLOB && value.blob.pBlobData && value.blob.cbSize>=sizeof(WAVEFORMATEX)){
            WAVEFORMATEXTENSIBLE format{};
            memcpy(&format,value.blob.pBlobData,(std::min)(sizeof(format),(size_t)value.blob.cbSize));
            if(value.blob.cbSize>=sizeof(WAVEFORMATEX)+format.Format.cbSize){
                readFormat(route,format.Format);route.formatSource=L"Configured format";
            }
        }
        PropVariantClear(&value);
    }
    if(route.direction!=L"Playback")return;
    using namespace winrt::Windows::Media::Audio;
    try{
        auto config=SpatialAudioDeviceConfiguration::GetForDeviceId(route.endpoint);
        if(!config){route.spatial=L"Unavailable";return;}
        auto active=config.ActiveSpatialAudioFormat();
        route.spatial=active.empty()?L"Off":active.c_str();
        if(active.empty())return;
        if(active==L"{00000000-0000-0000-0000-000000000000}"){route.spatial=L"None";return;}
        if(active==SpatialAudioFormatSubtype::WindowsSonic())route.spatial=L"Windows Sonic";
    }catch(const winrt::hresult_error& e){if(route.spatial.empty()){wchar_t error[24];swprintf_s(error,L"Unavailable 0x%08X",(unsigned)e.code().value);route.spatial=error;}}
}
void sizeMeter(Route& r){
    UINT count{};
    if(r.meter && SUCCEEDED(r.meter->GetMeteringChannelCount(&count)) && count<=256)r.peaks.resize(count);
}
std::vector<Route> discoverRoutes(){
    std::vector<Route> routes;
    ComPtr<IMMDeviceEnumerator> enumerator;
    if(!ok(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&enumerator)),L"Create endpoint enumerator"))return routes;
    for(auto flow:{eRender,eCapture}){
        ComPtr<IMMDeviceCollection> devices; UINT count{};
        if(!ok(enumerator->EnumAudioEndpoints(flow,DEVICE_STATE_ACTIVE,&devices),L"Active endpoints")||
           !ok(devices->GetCount(&count),L"Endpoint count"))continue;
        for(UINT i=0;i<count;++i){
            ComPtr<IMMDevice> device;ComText id;
            if(!ok(devices->Item(i,&device),L"Endpoint item")||!ok(device->GetId(&id.value),L"Endpoint ID"))continue;
            Route endpoint{};
            endpoint.endpoint=id.str();endpoint.direction=flow==eRender?L"Playback":L"Capture";endpoint.name=L"Unnamed endpoint";
            ComPtr<IPropertyStore> props;PROPVARIANT value{};
            if(SUCCEEDED(device->OpenPropertyStore(STGM_READ,&props))&&SUCCEEDED(props->GetValue(PKEY_Device_FriendlyName,&value))&&value.vt==VT_LPWSTR&&value.pwszVal)endpoint.name=value.pwszVal;
            PropVariantClear(&value);
            endpoint.meterStatus=device->Activate(__uuidof(IAudioMeterInformation),CLSCTX_ALL,nullptr,(void**)endpoint.meter.GetAddressOf());
            describeEndpoint(endpoint,device.Get(),props.Get());
            sizeMeter(endpoint);
            routes.push_back(endpoint);
            ComPtr<IAudioSessionManager2> manager;
            if(!ok(device->Activate(__uuidof(IAudioSessionManager2),CLSCTX_ALL,nullptr,(void**)manager.GetAddressOf()),L"Session manager",id.str()))continue;
            ComPtr<IAudioSessionEnumerator> list;int total{};
            if(!ok(manager->GetSessionEnumerator(&list),L"List sessions",id.str())||!ok(list->GetCount(&total),L"Session count",id.str()))continue;
            for(int j=0;j<total;++j){
                ComPtr<IAudioSessionControl> base;ComPtr<IAudioSessionControl2> session;ComText instance;
                if(!ok(list->GetSession(j,&base),L"Session",id.str())||!ok(base.As(&session),L"Session control",id.str())||!ok(session->GetSessionInstanceIdentifier(&instance.value),L"Session instance",id.str()))continue;
                Route route{};
                route.endpoint=endpoint.endpoint;route.name=endpoint.name;route.direction=endpoint.direction;
                route.session=instance.str();
                route.meterStatus=session.As(&route.meter);
                sizeMeter(route);
                route.channels=(unsigned)route.peaks.size();
                route.formatSource=L"Session meter channels";
                DWORD pid{};auto hr=session->GetProcessId(&pid);
                if(ok(hr,L"Session PID",route.session))route.pid=std::to_wstring(pid);
                route.association=hr==S_OK?L"Session":L"Shared or unattributed session";
                AudioSessionState state{};
                if(SUCCEEDED(session->GetState(&state)))route.state=state==AudioSessionStateActive?L"Active":state==AudioSessionStateExpired?L"Expired":L"Inactive";
                routes.push_back(route);
            }
        }
    }
    return routes;
}
class Notifications final : public Microsoft::WRL::RuntimeClass<Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>,IMMNotificationClient>{
    std::mutex gate;
    std::vector<std::vector<wstring>> pending;
    unsigned dropped{};
    HRESULT add(LPCWSTR id,const wstring& kind,const wstring& detail=L""){
        FILETIME time{};
        GetSystemTimeAsFileTime(&time);
        ULARGE_INTEGER stamp{};
        stamp.LowPart=time.dwLowDateTime;
        stamp.HighPart=time.dwHighDateTime;
        std::lock_guard lock(gate);
        if(pending.size()<2048)pending.push_back({id?id:L"",kind,detail,std::to_wstring(stamp.QuadPart)});
        else ++dropped;
        return S_OK;
    }
public:
    HRESULT STDMETHODCALLTYPE OnDeviceAdded(LPCWSTR id) override{return add(id,L"Endpoint added");}
    HRESULT STDMETHODCALLTYPE OnDeviceRemoved(LPCWSTR id) override{return add(id,L"Endpoint removed");}
    HRESULT STDMETHODCALLTYPE OnDeviceStateChanged(LPCWSTR id,DWORD state) override{
        return add(id,L"Endpoint state",std::to_wstring(state));
    }
    HRESULT STDMETHODCALLTYPE OnDefaultDeviceChanged(EDataFlow flow,ERole role,LPCWSTR id) override{
        return add(id,L"Default changed",wstring(flow==eRender?L"Playback":L"Capture")+L" / "+
            (role==eConsole?L"Console":role==eMultimedia?L"Multimedia":L"Communications"));
    }
    HRESULT STDMETHODCALLTYPE OnPropertyValueChanged(LPCWSTR id,const PROPERTYKEY key) override{
        return add(id,L"Property changed",propertyName(key));
    }
    bool flush(){
        std::vector<std::vector<wstring>> batch;
        unsigned lost{};
        {
            std::lock_guard lock(gate);
            batch.swap(pending);
            lost=dropped;
            dropped=0;
        }
        if(lost)row({L"error",L"Endpoint notifications dropped",std::to_wstring(lost)});
        for(const auto& item:batch)row({L"event",item[0],item[1],item[2],item[3]});
        return !batch.empty();
    }
};

void monitor(){
    auto observer=Microsoft::WRL::Make<Notifications>();
    ComPtr<IMMDeviceEnumerator> devices;
    bool subscribed=ok(CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&devices)),L"Notification setup") &&
        ok(devices->RegisterEndpointNotificationCallback(observer.Get()),L"Endpoint notifications");
    std::vector<Route> routes;
    for(unsigned tick=0;;++tick){
        if(observer->flush() || tick%8==0)routes=discoverRoutes();
        for(auto& route:routes){
            float peak{};auto hr=route.meter?route.meter->GetPeakValue(&peak):route.meterStatus;
            wchar_t code[16];swprintf_s(code,L"0x%08X",(unsigned)hr);
            wstring peaks;
            if(!route.peaks.empty() && SUCCEEDED(route.meter->GetChannelsPeakValues((UINT)route.peaks.size(),route.peaks.data()))){
                for(auto sample:route.peaks){if(!peaks.empty())peaks+=L",";peaks+=std::to_wstring(sample);}
            }
            row({L"route",route.endpoint,route.name,route.direction,route.session,route.pid,route.state,route.association,
                SUCCEEDED(hr)?std::to_wstring(peak):L"",code,std::to_wstring(route.channels),std::to_wstring(route.mask),std::to_wstring(route.rate),route.formatSource,route.spatial,peaks});
        }
        row({L"frame"});std::cout.flush();
        if(!std::cout.good()){if(subscribed)devices->UnregisterEndpointNotificationCallback(observer.Get());return;}
        Sleep(250);
    }
}
int main(int argc,char** argv){
    if(!ok(CoInitializeEx(nullptr,COINIT_MULTITHREADED),L"Initialize COM")) return 1;
    int result=0;
    if(argc==2 && std::string(argv[1])=="--monitor")monitor();else result=collect();
    CoUninitialize();return result;
}

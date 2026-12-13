const start=document.querySelector("#start"), stopButton=document.querySelector("#stop"), statusText=document.querySelector("#status");
let timer, running=false;
function stop(){
  running=false;
  clearTimeout(timer);
  start.disabled=false;
  stopButton.disabled=true;
  statusText.textContent="Stopped. The last sample expires automatically.";
}
stopButton.onclick=stop;
start.onclick=async()=>{
  start.disabled=true;
  try{
    const file=await showSaveFilePicker({suggestedName:"GraphAudioTabs.json",types:[{description:"Audio tab metadata",accept:{"application/json":[".json"]}}]});
    running=true;
    stopButton.disabled=false;
    async function sample(){
      try{
        const tabs=(await chrome.tabs.query({audible:true})).map(t=>({TabId:t.id,WindowId:t.windowId,Muted:t.mutedInfo?.muted??null}));
        if(!running)return;
        const writer=await file.createWritable();
        await writer.write(JSON.stringify({Schema:"GraphAudioTabs/1",Utc:new Date().toISOString(),Tabs:tabs}));
        await writer.close();
        if(!running)return;
        statusText.textContent=tabs.length+" recent audible tab(s) · "+new Date().toLocaleTimeString();
        timer=setTimeout(sample,1000);
      }catch(error){stop();statusText.textContent=error.message;}
    }
    await sample();
  }catch(error){stop();statusText.textContent=error.message;}
};

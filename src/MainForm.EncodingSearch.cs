namespace FreedomSnapRec;

public sealed partial class MainForm
{
    static readonly string[] AdvancedSearchKeys=
    [
        "speed.balanceLabel","advanced.profile","advanced.chroma","advanced.depth","advanced.bframes",
        "tuning.low","tuning.screen","tuning.tune","tiles.columns","tiles.rows","vp9.rowMt",
        "amf.usage","gpu.asyncDepth","vp9.deadline","advanced.speed","vp9.lookahead",
        "utvideo.predictor","ffv1.slices","ffv1.coder","ffv1.context","ffv1.crc",
        "hdr.label","hdr.output.format","hdr.plus.output","hdr.plus.timing",
        "ffv1.hdrChroma","ffv1.fp16Option","hdr.conversionGpu","ffv1.gpuPerformance"
    ];
    static readonly string[] QpSearchKeys=
    [
        "ui.028","quality.lossless","settings.searchQpSlider","qp.modeHeading",
        "Fixed","Range","qp.manualBounds","qp.minimum","qp.maximum","qp.zeroHelp"
    ];

    internal IEnumerable<(string Group,Control Button,string Title,Func<bool> Open)> SearchableEncodingOptions(EncoderSettingsForm search)
    {
        if(advancedEncodingButton is {} advanced)
            foreach(string key in AdvancedSearchKeys)
            {
                string title=EncoderSettingsForm.SearchTitle(L.T(key));
                yield return (L.T("advanced.button"),advanced,title,()=>OpenEncodingSearchResult(search,key,title,qp:false));
            }
        foreach(string key in QpSearchKeys)
        {
            string title=EncoderSettingsForm.SearchTitle(key is "Fixed" or "Range"?L.ChoiceText(key):L.T(key));
            yield return (L.T("qp.label"),qpModeButton,title,()=>OpenEncodingSearchResult(search,key,title,qp:true));
        }
    }

    bool OpenEncodingSearchResult(EncoderSettingsForm search,string key,string title,bool qp)
    {
        if(openEncodingOptionsDialog is {IsDisposed:false,Visible:true} existing)
        {
            if((existing is QpModeDialog)!=qp)
            {
                HelpService.ShowText(search,title,L.T("settings.finishEncodingDialog",
                    L.T(existing is QpModeDialog?"qp.label":"advanced.button")));
                return false;
            }
            existing.Activate();
            EncoderSettingsForm.RevealEncodingSearchResult(existing,title);
            return true;
        }

        var config=SelectedEncoderSettings();
        config.QpMode=S("QpMode");
        config.KeyframeInterval=((NumericUpDown)inputs["KeyframeInterval"]).Value;
        config.Area=AdvancedCheckArea(config);
        string? reason=qp?QpSearchUnavailable(config,key):AdvancedSearchUnavailable(config,key);
        if(reason is not null)
        {
            HelpService.ShowText(search,title,reason);
            return false;
        }
        try
        {
            if(qp)OpenQpModeAt(title);
            else OpenAdvancedEncodingAt(title);
            return true;
        }
        catch(Exception error)
        {
            HelpService.ShowText(search,title,error.Message);
            return false;
        }
    }

    string? QpSearchUnavailable(Settings config,string key)
    {
        if(TargetBusy)return L.T("ui.078");
        if(key is "Range" or "qp.manualBounds" or "qp.minimum" or "qp.maximum")
        {
            if(!qpModesSelectable)return L.T("settings.searchRangeUnavailable");
            if(LosslessOptions.UsesVideoLossless(config))return L.T("settings.searchDisableLossless");
        }
        if(!qpModeButton.Enabled||key=="quality.lossless"&&!LosslessOptions.CanUseVideoLossless(config))
            return L.T("settings.searchEncodingUnavailable");
        return null;
    }

    string? AdvancedSearchUnavailable(Settings config,string key)
    {
        if(TargetBusy)return L.T("ui.078");
        if(config.CaptureTarget is "Audio" or "Webcam")return L.T("settings.searchScreenRecording");
        string codec=config.Codec;
        string? requiredCodec=key switch
        {
            "tuning.low" or "tuning.screen" or "tuning.tune" or "amf.usage"=>"AV1",
            "vp9.deadline" or "advanced.speed" or "vp9.lookahead"=>"VP9",
            "utvideo.predictor"=>"UtVideo",
            "ffv1.coder" or "ffv1.context" or "ffv1.crc" or "ffv1.hdrChroma" or "ffv1.fp16Option" or "ffv1.gpuPerformance"=>"FFV1",
            _=>null
        };
        if(requiredCodec is not null&&codec!=requiredCodec)
            return L.T("settings.searchEncodingNeedsCodec",L.ChoiceText(requiredCodec));

        bool h26x=codec is "H264" or "HEVC";
        bool av1Software=codec=="AV1"&&Av1Tuning.Software(config);
        bool vulkan=codec=="FFV1"&&Ffv1VulkanOptions.Uses(config);
        bool hdr=HdrRecordingOptions.Enabled(config);
        if(key=="hdr.conversionGpu"&&!hdr&&HdrRecordingOptions.Supported(config))
            return L.T("settings.searchEnableHdr");
        if((key is "hdr.output.format" or "hdr.plus.output" or "hdr.plus.timing")&&!hdr&&HdrRecordingOptions.Supported(config))
            return L.T("settings.searchEnableHdr");
        bool available=key switch
        {
            "speed.balanceLabel"=>EncodingSpeed.FieldFor(config) is not null,
            "advanced.profile" or "advanced.depth"=>h26x||codec=="AV1",
            "advanced.chroma"=>h26x||codec=="AV1"||codec=="VP9"&&hdr,
            "advanced.bframes"=>codec switch
            {
                "H264"=>H264BFrames.CanChange(config),
                "HEVC"=>hdr?H265BFrames.HdrCanChange(config):H265BFrames.CanChange(config),
                "AV1"=>Av1AdvancedOptions.CanChangeBFrames(config),
                _=>false
            },
            "tuning.low" or "tuning.screen" or "tuning.tune"=>av1Software,
            "tiles.columns" or "tiles.rows" or "vp9.rowMt"=>codec=="VP9"||av1Software,
            "amf.usage"=>Av1AmdOptions.Uses(config),
            "gpu.asyncDepth"=>vulkan||Av1AmdOptions.Uses(config),
            "ffv1.slices"=>codec is "FFV1" or "UtVideo",
            "hdr.label"=>codec switch
            {
                "H264"=>HdrH264Options.Available(config),
                "HEVC"=>HdrRecordingOptions.Supported(config),
                "AV1"=>HdrAv1Options.Available(config),
                "VP9"=>HdrVp9Options.Available(config),
                "FFV1"=>HdrFfv1Options.Available(config),
                _=>false
            },
            "ffv1.hdrChroma"=>hdr,
            "hdr.output.format"=>hdr&&HdrOutputOptions.SupportsHlg(config),
            "hdr.plus.output"=>hdr&&HdrOutputOptions.SupportsPlus(config)&&!HdrOutputOptions.Hlg(config),
            "hdr.plus.timing"=>HdrOutputOptions.Plus(config)&&HdrOutputOptions.CanRecordPlus(config),
            "ffv1.fp16Option"=>hdr&&vulkan&&config.Ffv1VulkanDevice.StartsWith("NVIDIA ",StringComparison.OrdinalIgnoreCase),
            "ffv1.gpuPerformance"=>vulkan,
            "hdr.conversionGpu"=>hdr,
            _=>true
        };
        if(available)return null;
        if((key is "ffv1.hdrChroma" or "ffv1.fp16Option")&&!hdr)return L.T("settings.searchEnableHdr");
        return L.T("settings.searchEncodingUnavailable");
    }
}

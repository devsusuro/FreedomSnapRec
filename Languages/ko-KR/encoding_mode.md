**Windows 자동선택과 인코더 직접 선택의 차이를 설명합니다.**

**선택 방식**
Windows 자동선택 : Windows가 자동 선택하도록 합니다.
Windows의 Media Foundation에 인코딩을 맡깁니다. ‘하드웨어 인코딩 요청’을 켜면 하드웨어 인코더를 사용할 수 있도록 요청하지만, GPU 사용이나 특정 제조사 선택을 보장하는 옵션은 아닙니다.
Microsoft 공식 설명 (클릭하여 열기):
https://learn.microsoft.com/en-us/windows/win32/medfound/mf-readwrite-enable-hardware-transforms

인코더 직접 선택에서는 코덱이 지원하는 CPU 소프트웨어, AMD AMF, NVIDIA NVENC, Intel QSV 또는 FFV1 Vulkan 장치를 지정합니다. GPU 인코딩에는 해당 GPU와 드라이버의 코덱 지원이 필요합니다. 초기화에 실패하면 오류를 표시하고 선택한 인코더를 유지합니다.

**비정상 종료 시 복구**
현재 Windows 자동선택 방식은 임시 영상을 MP4로, 인코더 직접 선택 방식은 MKV로 기록합니다. 비정상 종료로 MP4의 필수 인덱스 정보가 마무리되지 않으면, 읽을 수 있는 MKV보다 영상 복구가 어려울 수 있습니다. 이는 Windows 자동선택 자체보다 현재 임시 저장 형식의 차이에 따른 것입니다. 직접 선택 방식도 모든 손상이나 미기록 데이터를 복구할 수 있는 것은 아닙니다.
기존 INI에 저장된 선택은 유지합니다. 남은 파일은 설정(톱니바퀴 아이콘) → 녹화 → 미완료 녹화 복구에서 확인할 수 있습니다.

파일: encoding_mode.md

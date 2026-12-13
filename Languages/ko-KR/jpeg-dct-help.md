# JPEG DCT 알고리즘

JPEG는 DCT(이산 코사인 변환)를 사용해 픽셀 블록을 압축에 적합한 값으로 바꿉니다.

- **정밀 정수** · 정수 연산으로 정확하게 계산합니다.
- **빠른 정수** · 근사 정수 연산을 사용합니다. 높은 품질 설정에서는 오차가 더 눈에 띌 수 있고 속도 차이는 CPU에 따라 달라집니다.
- **부동 소수점** · 소수점을 사용하는 방식입니다. 정밀 정수 방식과 결과는 대체로 비슷하며 처리 시간이 더 걸릴 수 있습니다.

[libjpeg-turbo 사용 설명서](https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.2.1/doc/usage.txt)

* 파일명 : jpeg-dct-help.md

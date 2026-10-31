## MedianKernel=5
| step | node | WxH | ch | depth | unique | mean | changedPx(vs input) | changed% | maxAbsDiff | errors | info |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 0 | 加载图片 | 1536x1024 | 3 | 0 | 123430 | 43.5/43.8/44.4 | - | - | - |  | 已加载图片 工业金属质感静物构图.png（2666899 字节） |
| 1_gray | GrayscaleNode | 1536x1024 | 1 | 0 | 256 | 43.9 | 233193 | 14.83 | 3 |  |  |
| 2_median | MedianBlurNode | 1536x1024 | 1 | 0 | 250 | 42.5 | 1005924 | 63.95 | 211 |  |  |
| 3_threshold | ThresholdNode | 1536x1024 | 1 | 0 | 2 | 23.6 | 1541779 | 98.02 | 128 |  |  |
| 4_erode | ErodeNode | 1536x1024 | 1 | 0 | 2 | 16.5 | 44193 | 2.81 | 255 |  |  |
| 5_dilate | DilateNode | 1536x1024 | 1 | 0 | 2 | 22.5 | 37260 | 2.37 | 255 |  |  |
| 6_contours | FindContoursNode | 1536x1024 | 3 | 0 | 3 | 16.4/26.0/16.4 | 59087 | 3.76 | 255 |  | 轮廓检测：找到 64 个轮廓 |
| 6_mask | FindContours.Contours | 1536x1024 | 1 | 0 | 2 | 23.6 | 27298 | 1.74 | 255 |  | 轮廓检测：找到 64 个轮廓 |

Count = 64 (type Int32)
Pure-green (contour line) pixels in Image output = 59087

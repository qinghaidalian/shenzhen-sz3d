## MedianKernel=3
| step | node | WxH | ch | depth | unique | mean | changedPx(vs input) | changed% | maxAbsDiff | errors | info |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 0 | 加载图片 | 1536x1024 | 3 | 0 | 123430 | 43.5/43.8/44.4 | - | - | - |  | 已加载图片 工业金属质感静物构图.png（2666899 字节） |
| 1_gray | GrayscaleNode | 1536x1024 | 1 | 0 | 256 | 43.9 | 233193 | 14.83 | 3 |  |  |
| 2_median | MedianBlurNode | 1536x1024 | 1 | 0 | 256 | 43.1 | 908780 | 57.78 | 162 |  |  |
| 3_threshold | ThresholdNode | 1536x1024 | 1 | 0 | 2 | 24.5 | 1541779 | 98.02 | 128 |  |  |
| 4_erode | ErodeNode | 1536x1024 | 1 | 0 | 2 | 12.9 | 71913 | 4.57 | 255 |  |  |
| 5_dilate | DilateNode | 1536x1024 | 1 | 0 | 2 | 21.0 | 50188 | 3.19 | 255 |  |  |
| 6_contours | FindContoursNode | 1536x1024 | 3 | 0 | 3 | 14.4/24.8/14.4 | 64514 | 4.10 | 255 |  | 轮廓检测：找到 73 个轮廓 |
| 6_mask | FindContours.Contours | 1536x1024 | 1 | 0 | 2 | 21.0 | 32610 | 2.07 | 255 |  | 轮廓检测：找到 73 个轮廓 |

Count = 73 (type Int32)
Pure-green (contour line) pixels in Image output = 64514

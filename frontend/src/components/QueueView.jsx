import React, { useState } from 'react';
import axios from 'axios';
import { RefreshCw, Users } from 'lucide-react';

const QueueView = ({ queue, onRefresh }) => {
    const [loading, setLoading] = useState(false);

    const handleReorder = async () => {
        setLoading(true);
        try {
            const token = localStorage.getItem('token');
            await axios.post('/api/queue/reorder', {}, {
                headers: { Authorization: `Bearer ${token}` }
            });
            onRefresh();
        } catch (error) {
            console.error('Reorder failed', error);
        } finally {
            setLoading(false);
        }
    };

    return (
        <div className="bg-white rounded-lg shadow-sm border border-gray-100 sticky top-8 h-[calc(100vh-120px)] flex flex-col">
            {/* Fixed Header */}
            <div className="p-4 border-b border-gray-200 flex-shrink-0">
                <div className="flex justify-between items-center mb-2">
                    <h2 className="text-lg font-bold text-gray-800">Live Queue</h2>
                    <div className="bg-indigo-100 text-indigo-700 px-3 py-1 rounded-full text-sm font-bold">
                        {queue.length} Waiting
                    </div>
                </div>
                <button
                    onClick={handleReorder}
                    disabled={loading}
                    className="w-full bg-gradient-to-r from-indigo-500 to-purple-600 hover:from-indigo-600 hover:to-purple-700 text-white px-4 py-2 rounded-md text-sm font-medium transition flex items-center justify-center gap-2 disabled:opacity-50"
                >
                    <RefreshCw size={16} className={loading ? 'animate-spin' : ''} />
                    Smart Reorder
                </button>
            </div>

            {/* Scrollable Queue Items - Chat Style */}
            <div className="flex-1 overflow-y-auto p-4 space-y-3 scroll-smooth-queue"
                style={{
                    scrollbarWidth: 'thin',
                    scrollbarColor: '#818cf8 #e0e7ff'
                }}>
                <style>{`
                    /* Custom scrollbar for queue */
                    .scroll-smooth-queue::-webkit-scrollbar {
                        width: 8px;
                    }
                    .scroll-smooth-queue::-webkit-scrollbar-track {
                        background: #e0e7ff;
                        border-radius: 4px;
                    }
                    .scroll-smooth-queue::-webkit-scrollbar-thumb {
                        background: #818cf8;
                        border-radius: 4px;
                    }
                    .scroll-smooth-queue::-webkit-scrollbar-thumb:hover {
                        background: #6366f1;
                    }
                `}</style>

                {queue.length === 0 ? (
                    <div className="text-center py-12">
                        <Users className="mx-auto text-gray-300 mb-3" size={48} />
                        <p className="text-gray-400 text-sm">No patients waiting</p>
                    </div>
                ) : (
                    queue.map((entry, index) => {
                        const isNowServing = index === 0;
                        const isUpNext = index === 1;
                        const slotTime = entry.slotTime ? new Date(entry.slotTime).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) : '';

                        return (
                            <div
                                key={entry.appointmentId || entry.id}
                                className={`p-4 rounded-lg border-l-4 transition-all shadow-sm ${isNowServing
                                    ? 'bg-gradient-to-r from-green-50 to-emerald-50 border-emerald-500'
                                    : isUpNext
                                        ? 'bg-gradient-to-r from-yellow-50 to-amber-50 border-amber-500'
                                        : 'bg-gray-50 border-gray-300'
                                    }`}
                            >
                                <div className="flex justify-between items-center mb-2">
                                    <div className="flex items-center gap-2">
                                        <div className={`w-8 h-8 rounded-full flex items-center justify-center font-bold text-sm ${isNowServing ? 'bg-emerald-600 text-white' :
                                            isUpNext ? 'bg-amber-600 text-white' :
                                                'bg-indigo-600 text-white'
                                            }`}>
                                            #{entry.position}
                                        </div>
                                        {isNowServing && (
                                            <span className="bg-emerald-600 text-white px-2 py-1 rounded text-xs font-bold animate-pulse">
                                                NOW SERVING
                                            </span>
                                        )}
                                        {isUpNext && (
                                            <span className="bg-amber-600 text-white px-2 py-1 rounded text-xs font-bold">
                                                UP NEXT
                                            </span>
                                        )}
                                    </div>
                                </div>

                                <div className="flex items-center justify-between">
                                    <div>
                                        <p className="font-semibold text-gray-900">
                                            {entry.patientName || 'Unknown'}
                                        </p>
                                        <p className="text-xs text-gray-500 font-mono mt-1">
                                            {slotTime}
                                        </p>
                                    </div>
                                    <div className="text-right">
                                        <p className="text-xs text-gray-400">Est. Wait</p>
                                        <p className="font-semibold text-gray-700">~{entry.estimatedWait || (index * 10)} min</p>
                                    </div>
                                </div>
                            </div>
                        );
                    })
                )}
            </div>
        </div>
    );
};

export default QueueView;
